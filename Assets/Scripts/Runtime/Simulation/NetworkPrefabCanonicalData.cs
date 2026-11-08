using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One registered network-prefab row. The digest is computed from normalized
    /// gameplay composition by NetworkPrefabCanonicalizer in the editor, then shipped
    /// as generated data so connection approval never depends on AssetDatabase.
    /// </summary>
    public readonly struct NetworkPrefabRevisionEntry
    {
        public readonly uint StableContentId;
        public readonly ContentHash256 CanonicalDigest;

        public NetworkPrefabRevisionEntry(uint stableContentId, ContentHash256 canonicalDigest)
        {
            StableContentId = stableContentId;
            CanonicalDigest = canonicalDigest;
        }

        public void ValidateOrThrow()
        {
            if (StableContentId == 0U)
                throw new InvalidOperationException("Network prefab entry has no stable content id.");
            if (MapColliderCanonicalizer.IsZero(CanonicalDigest))
                throw new InvalidOperationException(
                    "Network prefab " + StableContentId + " has an empty canonical digest.");
        }
    }

    /// <summary>
    /// Canonical network-prefab gameplay surface. Presentation-only nodes and components
    /// are deliberately absent. Included gameplay components are explicit; every
    /// Unity-serialized field on them must be classified by SimField metadata or an
    /// explicit exclusion, while SimConfig fields are encoded in stable declaring-type/name
    /// order. Collision shapes, gameplay layers, physics materials, CharacterController
    /// and Rigidbody properties are encoded independently of SimField metadata.
    /// </summary>
    public static class NetworkPrefabCanonicalizer
    {
        const int MicroScale = 1000000;

        static readonly HashSet<string> GameplayComponentTypes =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Tarsiege.AmmoInventory",
                // The base-defense wave's three, all on Dep_Turret (7013) or Dep_Mine
                // (7014). Each of them decides damage, so each is gameplay in the plainest
                // sense: BaseTurret owns the mount, the barrel reference and the trigger;
                // TurretBrain owns which target that trigger points at; DeployableMine owns
                // when a blast happens and how big it is. They are listed explicitly even
                // though each would now be admitted anyway by HasSimConfigField — the
                // allowlist is what a reader consults to answer "is this gameplay", and an
                // implicit answer that depends on whether someone remembered a [SimField]
                // is the drift this set exists to prevent.
                "Tarsiege.BaseTurret",
                "Tarsiege.DeployableMine",
                "Tarsiege.EnergyPool",
                "Tarsiege.FlareDispenser",
                "Tarsiege.FlyerMotor",
                "Tarsiege.GroundProbe",
                "Tarsiege.Health",
                "Tarsiege.InteractionProbe",
                // The deployables-breadth wave's two, on Dep_InvStation (7015) and on both
                // Dep_PulseSensor (7016) and Dep_MotionSensor (7017) — one component, two
                // prefabs, distinguished only by their SimConfig numbers, which is exactly
                // what the digest has to capture.
                //
                // InventoryStation is gameplay because it MUTATES a player: it repairs
                // health, restores energy and restocks ammo, and its rates are the tuning
                // two peers must agree about. PulseSensor is the harder call and is listed
                // deliberately rather than by accident: it mutates nothing, but its radius,
                // team and motion threshold decide WHO CAN BE SEEN, and a build whose motion
                // sensor reached 30 m playing against one whose reached 60 m is a content
                // disagreement in the plainest sense. Detection range is gameplay even
                // though detection itself is a read.
                "Tarsiege.InventoryStation",
                "Tarsiege.Networking.NetworkEntityPolicyAuthoring",
                "Tarsiege.Networking.NetworkPlayerOwnership",
                "Tarsiege.PackController",
                "Tarsiege.PlayerAvatar",
                "Tarsiege.PlayerInputRelay",
                "Tarsiege.PlayerMotor",
                "Tarsiege.Projectile",
                "Tarsiege.PulseSensor",
                "Tarsiege.TargetableEntity",
                "Tarsiege.TurretBrain","Tarsiege.VehicleRoot",
                "Tarsiege.VehicleSeat",
                "Tarsiege.WeaponController",
                "Unity.Netcode.Components.NetworkTransform",
                "Unity.Netcode.NetworkObject",
            };

        // Whole-prefab classification. A component absent from both sets fails the
        // forge, even if it has no SimField attributes, so newly added gameplay does
        // not disappear behind the allowlist.
        static readonly HashSet<string> PresentationComponentTypes =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Tarsiege.ArmorVisualController",
                "Tarsiege.CameraDirector",
                "Tarsiege.CameraModeController",
                "Tarsiege.FirstPersonArmPresentation",
                // Camera-space key/fill/rim rig for the held 1P weapon: local-only
                // lights on the Player layer, no networked state — a build without it
                // renders differently and simulates identically.
                "Tarsiege.FirstPersonWeaponLighting",
                "Tarsiege.FirstPersonWeaponMotion",
                "Tarsiege.JetpackMotionState",
                "Tarsiege.JetpackSkiElectricField",
                "Tarsiege.JetpackThrowAction",
                "Tarsiege.JetpackVisualController",
                "Tarsiege.Networking.Presentation.NetworkOwnerPresentationGate",
                // ReplicatedImpactCue is a NetworkBehaviour, and it still belongs HERE
                // rather than beside NetworkTransform in CompositionOnlyComponentTypes.
                // NetworkTransform's presence is a fact two peers must agree about — "this
                // prefab replicates its transform" changes what arrives on the wire. An
                // explosion cue changes nothing a peer could disagree with: it draws the
                // projectile's own authored FX on the despawn NGO already sends, holds no
                // NetworkVariable, declares no RPC, and a build without it takes the same
                // damage at the same tick as a build with it. So it is presentation in the
                // same sense ArmorVisualController is, and it does not move the digest.
                "Tarsiege.Networking.ReplicatedImpactCue",
                "Tarsiege.PlayerAnimationDriver",
                "Tarsiege.ProjectileFlightFx",
                "Tarsiege.RibbonTrail",
                "Tarsiege.SfxSourceTag",
                "Tarsiege.ViewmodelController",
                "Tarsiege.WeaponFeelController",
                "Tarsiege.WeaponMechanicalAnimator",
                // Pooled casing ejection — flight/tumble/lifetime of a visible shell,
                // nothing a peer could disagree with.
                "Tarsiege.WeaponShellEjector",
                "Tarsiege.VehicleJetRig",

                "Tarsiege.WeaponPresentation",
                "Unity.Cinemachine.CinemachineCamera",
                // Camera-collision helpers from the legacy 3P framing restore —
                // local view plumbing, nothing replicated.
                "Unity.Cinemachine.CinemachineDecollider",
                "Unity.Cinemachine.CinemachineDeoccluder",
                "Unity.Cinemachine.CinemachineFollow",
                "Unity.Cinemachine.CinemachineHardLookAt",
                "Unity.Cinemachine.CinemachineImpulseListener",
                "UnityEngine.Animation",
                "UnityEngine.Animations.Rigging.Rig",
                "UnityEngine.Animations.Rigging.RigBuilder",
                "UnityEngine.Animations.Rigging.TwoBoneIKConstraint",
                "UnityEngine.Animator",
                "UnityEngine.AudioSource",
                "UnityEngine.Light",
                "UnityEngine.LODGroup",
                "UnityEngine.LineRenderer",
                "UnityEngine.MeshFilter",
                "UnityEngine.MeshRenderer",
                "UnityEngine.ParticleSystem",
                "UnityEngine.ParticleSystemRenderer",
                "UnityEngine.SkinnedMeshRenderer",
                "UnityEngine.TrailRenderer",
            };

        // Explicit runtime/editor state exclusions on otherwise-gameplay components.
        // Everything else serialized is canonical, tagged or not.
        static readonly HashSet<string> ExcludedGameplayFields =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Tarsiege.FlyerMotor.moveInput",
                "Tarsiege.FlyerMotor.liftInput",
                "Tarsiege.FlyerMotor.lookInput",
                "Tarsiege.FlyerMotor.boostHeld",
                "Tarsiege.FlyerMotor.PilotPresent",                "Tarsiege.PlayerInputRelay.lookSensitivity",                "Tarsiege.PlayerInputRelay.padLookSensitivity",
                "Tarsiege.PlayerInputRelay.invertY",
                "Tarsiege.PlayerInputRelay.skiToggle",


                "Tarsiege.PlayerAvatar.cameraRig",                "Tarsiege.PlayerAvatar.motor",
                "Tarsiege.PlayerAvatar.relay",
                "Tarsiege.PlayerAvatar.energy",
                "Tarsiege.PlayerAvatar.health",
                "Tarsiege.PlayerAvatar.weapons",
                "Tarsiege.PlayerAvatar.packs",
                "Tarsiege.PlayerAvatar.ammo",
                "Tarsiege.PlayerAvatar.interaction",
                "Tarsiege.PlayerAvatar.targetable",

                "Tarsiege.VehicleSeat.seatCamera",

                // The name of an FX prefab spawned on detonation. Projectile itself is
                // gameplay — it integrates flight and applies the damage — but this one
                // authored string decides only which explosion is drawn, and a peer that
                // drew a different one would still take the same damage at the same tick.
                "Tarsiege.Projectile.explosionFxName",

                // Same argument, same one field, different component. A mine that drew a
                // different fireball still dealt the same damage at the same tick.
                "Tarsiege.DeployableMine.explosionFxName",

                "Tarsiege.VehicleRoot.IncomingLock",
                "Tarsiege.Networking.NetworkPlayerOwnership.ShowTopMostFoldoutHeaderGroup",
            };

        // NGO's NetworkObject is canonical by component presence. Its public fields
        // mix runtime callbacks/state with transport settings; NGO's registered prefab
        // identity is the stable 7001..7004 id, not GlobalObjectIdHash.
        //
        // NetworkTransform joins it on the same terms and for the same reason: it is a
        // third-party NetworkBehaviour whose ~15 public fields carry no [SimField] and
        // never could, and it inherits NetworkBehaviour's editor-only foldout flag on top.
        // Its PRESENCE is the composition fact worth hashing — "this prefab replicates its
        // transform" — and that is what a peer must agree with us about. THE KNOWN GAP,
        // stated rather than hidden: two builds whose discs differ only in a
        // NetworkTransform SETTING (one syncs scale, the other does not) hash identically
        // and would approve each other. That is the identical gap NetworkObject has
        // carried since C4; both are closed by the same future work, not by pretending a
        // package type can be annotated.
        static readonly HashSet<string> CompositionOnlyComponentTypes =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Unity.Netcode.Components.NetworkTransform",
                "Unity.Netcode.NetworkObject",
            };

        public static ContentHash256 ComputeDigest(
            GameObject prefabRoot,
            Func<UnityEngine.Object, uint> stableContentId,
            Func<PhysicsMaterial, string> physicsMaterialGuid)
        {
            byte[] bytes = Encode(prefabRoot, stableContentId, physicsMaterialGuid);
            using (SHA256 sha = SHA256.Create())
                return FromDigest(sha.ComputeHash(bytes));
        }

        public static byte[] Encode(
            GameObject prefabRoot,
            Func<UnityEngine.Object, uint> stableContentId,
            Func<PhysicsMaterial, string> physicsMaterialGuid)
        {
            if (prefabRoot == null) throw new ArgumentNullException(nameof(prefabRoot));
            if (stableContentId == null) throw new ArgumentNullException(nameof(stableContentId));
            
            ValidateCoverage(prefabRoot);
if (physicsMaterialGuid == null)
                throw new ArgumentNullException(nameof(physicsMaterialGuid));

            var records = new List<ComponentRecord>();
            Component[] all = prefabRoot.GetComponentsInChildren<Component>(true);
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < all.Length; i++)
            {
                Component component = all[i];
                if (component == null)
                    throw new InvalidOperationException(
                        "Registered network prefab contains a missing script.");
                if (component is Transform) continue;

                Type type = component.GetType();
                bool included = GameplayComponentTypes.Contains(type.FullName) ||
                    HasSimConfigField(type) || component is Collider || component is Rigidbody;
                if (!included) continue;

                string path = StablePath(prefabRoot.transform, component.transform);
                string ordinalKey = path + "\n" + type.FullName;
                int ordinal;
                ordinals.TryGetValue(ordinalKey, out ordinal);
                ordinals[ordinalKey] = ordinal + 1;
                records.Add(new ComponentRecord(path, type.FullName, ordinal, component));
            }
            records.Sort(ComponentRecord.Compare);

            var writer = new Writer(512);
            writer.Byte(1);
            writer.UInt((uint)records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                ComponentRecord record = records[i];
                Component component = record.Component;
                writer.String(record.Path);
                writer.String(record.TypeName);
                writer.Int(record.Ordinal);
                writer.Bool(component.gameObject.activeSelf);
                writer.Int(component.gameObject.layer);
                WriteWorldTransform(writer, prefabRoot.transform, component.transform);
                var behaviour = component as Behaviour;
                writer.Bool(behaviour == null || behaviour.enabled);

                CharacterController controller = component as CharacterController;
                if (controller != null)
                {
                    writer.Byte(1);
                    WriteColliderCommon(writer, controller, physicsMaterialGuid);
                    writer.Vector3(controller.center);
                    writer.Float(controller.radius);
                    writer.Float(controller.height);
                    writer.Float(controller.slopeLimit);
                    writer.Float(controller.stepOffset);
                    writer.Float(controller.skinWidth);
                    writer.Float(controller.minMoveDistance);
                    writer.Bool(controller.detectCollisions);
                    writer.Bool(controller.enableOverlapRecovery);
                }
                else
                {
                    Collider collider = component as Collider;
                    if (collider != null)
                    {
                        writer.Byte(2);
                        WriteColliderCommon(writer, collider, physicsMaterialGuid);
                        WriteShape(writer, MapColliderCanonicalizer.CaptureShape(collider, false));
                    }
                    else
                    {
                        Rigidbody body = component as Rigidbody;
                        if (body != null)
                        {
                            writer.Byte(3);
                            WriteRigidbody(writer, body);
                        }
                        else
                        {
                            writer.Byte(4);
                            WriteSimConfigFields(
                                writer, prefabRoot.transform, component, stableContentId);
                        }
                    }
                }
            }
            return writer.ToArray();
        }

        public static string[] SerializedSimConfigFieldNames(GameObject prefabRoot)
        {
            if (prefabRoot == null) throw new ArgumentNullException(nameof(prefabRoot));
            var names = new List<string>();
            Component[] components = prefabRoot.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null) continue;
                Type type = component.GetType();
                if (!GameplayComponentTypes.Contains(type.FullName)) continue;
                List<FieldInfo> fields = SerializedSimConfigFields(type);
                for (int f = 0; f < fields.Count; f++)
                    names.Add(type.FullName + "." + fields[f].Name);
            }
            names.Sort(StringComparer.Ordinal);
            return names.ToArray();
        }

        static void WriteSimConfigFields(
            Writer writer,
            Transform root,
            Component component,
            Func<UnityEngine.Object, uint> stableContentId)
        {
            List<FieldInfo> fields = CanonicalFields(component.GetType());
            writer.UInt((uint)fields.Count);
            for (int i = 0; i < fields.Count; i++)
            {
                FieldInfo field = fields[i];
                writer.String(field.DeclaringType.FullName);
                writer.String(field.Name);
                WriteValue(writer, root, field.FieldType, field.GetValue(component), stableContentId);
            }
        }

        static List<FieldInfo> SerializedSimConfigFields(Type type)
        {
            FieldInfo[] all = type.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var fields = new List<FieldInfo>();
            for (int i = 0; i < all.Length; i++)
            {
                FieldInfo field = all[i];
                if (field.IsStatic || field.IsNotSerialized) continue;
                bool serialized = field.IsPublic ||
                    Attribute.IsDefined(field, typeof(SerializeField), true);
                if (!serialized) continue;
                var classification = (SimFieldAttribute)Attribute.GetCustomAttribute(
                    field, typeof(SimFieldAttribute), true);
                if (classification != null &&
                    classification.Classification == SimFieldClass.SimConfig)
                    fields.Add(field);
            }
            fields.Sort((left, right) =>
            {
                int declaring = string.CompareOrdinal(
                    left.DeclaringType.FullName, right.DeclaringType.FullName);
                return declaring != 0 ? declaring :
                    string.CompareOrdinal(left.Name, right.Name);
            });
            return fields;
        }

        static void WriteValue(
            Writer writer,
            Transform root,
            Type type,
            object value,
            Func<UnityEngine.Object, uint> stableContentId)
        {
            if (type == typeof(bool)) { writer.Byte(1); writer.Bool((bool)value); return; }
            if (type == typeof(byte)) { writer.Byte(2); writer.Byte((byte)value); return; }
            if (type == typeof(short)) { writer.Byte(3); writer.Int((short)value); return; }
            if (type == typeof(ushort)) { writer.Byte(4); writer.UInt((ushort)value); return; }
            if (type == typeof(int)) { writer.Byte(5); writer.Int((int)value); return; }
            if (type == typeof(uint)) { writer.Byte(6); writer.UInt((uint)value); return; }
            if (type == typeof(long)) { writer.Byte(7); writer.ULong(unchecked((ulong)(long)value)); return; }
            if (type == typeof(ulong)) { writer.Byte(8); writer.ULong((ulong)value); return; }
            if (type == typeof(float)) { writer.Byte(9); writer.Float((float)value); return; }
            if (type == typeof(double))
            {
                double number = (double)value;
                if (double.IsNaN(number) || double.IsInfinity(number))
                    throw new InvalidOperationException("Non-finite prefab content.");
                writer.Byte(10);
                writer.ULong(unchecked((ulong)BitConverter.DoubleToInt64Bits(number)));
                return;
            }
            if (type.IsEnum)
            {
                writer.Byte(11);
                writer.String(type.FullName);
                writer.ULong(Convert.ToUInt64(value));
                return;
            }
            if (type == typeof(Vector2)) { writer.Byte(12); Vector2 v=(Vector2)value; writer.Float(v.x); writer.Float(v.y); return; }
            if (type == typeof(Vector3)) { writer.Byte(13); writer.Vector3((Vector3)value); return; }
            if (type == typeof(Quaternion)) { writer.Byte(14); writer.Quaternion((Quaternion)value); return; }
            if (type == typeof(string))
            {
                writer.Byte(18);
                writer.Bool(value != null);
                if (value != null) writer.String((string)value);
                return;
            }
            if (type.IsArray)
            {
                writer.Byte(19);
                Array array = (Array)value;
                writer.UInt(array == null ? 0U : checked((uint)array.Length + 1U));
                if (array != null)
                    for (int i = 0; i < array.Length; i++)
                        WriteValue(
                            writer, root, type.GetElementType(), array.GetValue(i),
                            stableContentId);
                return;
            }

            UnityEngine.Object unityObject = value as UnityEngine.Object;
            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                if (unityObject == null) { writer.Byte(15); return; }
                Transform referenceTransform = unityObject as Transform;
                Component referenceComponent = unityObject as Component;
                GameObject referenceObject = unityObject as GameObject;
                if (referenceTransform == null && referenceComponent != null)
                    referenceTransform = referenceComponent.transform;
                if (referenceTransform == null && referenceObject != null)
                    referenceTransform = referenceObject.transform;
                if (referenceTransform != null)
                {
                    writer.Byte(16);
                    writer.String(StablePath(root, referenceTransform));
                    writer.String(unityObject.GetType().FullName);
                    WriteWorldTransform(writer, root, referenceTransform);
                    return;
                }
                uint id = stableContentId(unityObject);
                if (id == 0U)
                    throw new InvalidOperationException(
                        componentName(unityObject) + " has no stable content id.");
                writer.Byte(17);
                writer.UInt(id);
                return;
            }
            throw new InvalidOperationException(
                "No canonical prefab codec for SimConfig field type " + type.FullName + ".");
        }

        static string componentName(UnityEngine.Object value) =>
            value == null ? "<null>" : value.GetType().FullName + " '" + value.name + "'";

        static void WriteColliderCommon(
            Writer writer, Collider collider, Func<PhysicsMaterial, string> guid)
        {
            writer.Bool(collider.enabled);
            writer.Bool(collider.isTrigger);
            writer.Bool(collider.providesContacts);
            writer.Bool(collider.hasModifiableContacts);
            writer.Float(collider.contactOffset);
            writer.UInt(unchecked((uint)collider.includeLayers.value));
            writer.UInt(unchecked((uint)collider.excludeLayers.value));
            writer.Int(collider.layerOverridePriority);
            string materialGuid = collider.sharedMaterial == null
                ? null : guid(collider.sharedMaterial);
            MapPhysicsMaterialData material =
                MapColliderCanonicalizer.CaptureMaterial(collider.sharedMaterial, materialGuid);
            writer.Bool(material.IsAssigned);
            writer.ULong(material.IdentityA);
            writer.ULong(material.IdentityB);
            writer.Int(material.DynamicFrictionMicro);
            writer.Int(material.StaticFrictionMicro);
            writer.Int(material.BouncinessMicro);
            writer.Byte(material.FrictionCombine);
            writer.Byte(material.BounceCombine);
        }

        static void WriteShape(Writer writer, MapColliderShapeData shape)
        {
            shape.ValidateOrThrow(1U);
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

        static void WriteRigidbody(Writer writer, Rigidbody body)
        {
            writer.Float(body.mass);
            writer.Float(body.linearDamping);
            writer.Float(body.angularDamping);
            writer.Bool(body.useGravity);
            writer.Bool(body.isKinematic);
            writer.Bool(body.detectCollisions);
            writer.Int((int)body.collisionDetectionMode);
            writer.Int((int)body.constraints);
            writer.Float(body.sleepThreshold);
            writer.Float(body.maxAngularVelocity);
            writer.Float(body.maxLinearVelocity);
            writer.Float(body.maxDepenetrationVelocity);
            writer.Int(body.solverIterations);
            writer.Int(body.solverVelocityIterations);
            writer.UInt(unchecked((uint)body.includeLayers.value));
            writer.UInt(unchecked((uint)body.excludeLayers.value));
            writer.Bool(body.automaticCenterOfMass);
            writer.Bool(body.automaticInertiaTensor);
            if (!body.automaticCenterOfMass) writer.Vector3(body.centerOfMass);
            if (!body.automaticInertiaTensor)
            {
                writer.Vector3(body.inertiaTensor);
                writer.Quaternion(body.inertiaTensorRotation);
            }
        }

        static void WriteWorldTransform(Writer writer, Transform root, Transform target)
        {
            Matrix4x4 matrix = root.worldToLocalMatrix * target.localToWorldMatrix;
            writer.Vector3(matrix.GetPosition());
            writer.Quaternion(matrix.rotation);
            writer.Vector3(matrix.lossyScale);
        }

        static string StablePath(Transform root, Transform target)
        {
            if (root == null || target == null) throw new ArgumentNullException();
            if (target == root) return "/";
            var segments = new List<string>();
            Transform current = target;
            while (current != root)
            {
                Transform parent = current.parent;
                if (parent == null)
                    throw new InvalidOperationException(
                        "A serialized prefab reference points outside the registered prefab.");
                int occurrence = 0;
                for (int i = 0; i < current.GetSiblingIndex(); i++)
                {
                    Transform sibling = parent.GetChild(i);
                    if (string.Equals(sibling.name, current.name, StringComparison.Ordinal) &&
                        HasCanonicalSubtree(sibling))
                        occurrence++;
                }
                segments.Add(current.name + "#" + occurrence);
                current = parent;
            }
            segments.Reverse();
            return "/" + string.Join("/", segments);
        }

        static bool HasCanonicalSubtree(Transform root)
        {
            Component[] components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null || component is Transform) continue;
                Type type = component.GetType();
                if (component is Collider || component is Rigidbody ||
                    GameplayComponentTypes.Contains(type.FullName) || HasSimConfigField(type))
                    return true;
            }
            return false;
        }


        static ContentHash256 FromDigest(byte[] digest)
        {
            return new ContentHash256(
                ReadULong(digest, 0), ReadULong(digest, 8),
                ReadULong(digest, 16), ReadULong(digest, 24));
        }

        static ulong ReadULong(byte[] bytes, int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++) value |= (ulong)bytes[offset + i] << (i * 8);
            return value;
        }

        readonly struct ComponentRecord
        {
            public readonly string Path;
            public readonly string TypeName;
            public readonly int Ordinal;
            public readonly Component Component;

            public ComponentRecord(string path, string typeName, int ordinal, Component component)
            {
                Path = path;
                TypeName = typeName;
                Ordinal = ordinal;
                Component = component;
            }

            public static int Compare(ComponentRecord left, ComponentRecord right)
            {
                int path = string.CompareOrdinal(left.Path, right.Path);
                if (path != 0) return path;
                int type = string.CompareOrdinal(left.TypeName, right.TypeName);
                return type != 0 ? type : left.Ordinal.CompareTo(right.Ordinal);
            }
        }

        sealed class Writer
        {
            readonly List<byte> _bytes;

            public Writer(int capacity) { _bytes = new List<byte>(capacity); }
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
                    throw new InvalidOperationException("Non-finite prefab content.");
                Int(BitConverter.SingleToInt32Bits(value));
            }
            public void Vector3(Vector3 value) { Float(value.x); Float(value.y); Float(value.z); }
            public void Quaternion(Quaternion value)
            {
                if (value.w < 0f) value = new Quaternion(-value.x, -value.y, -value.z, -value.w);
                Float(value.x); Float(value.y); Float(value.z); Float(value.w);
            }
            public void String(string value)
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                byte[] utf8 = Encoding.UTF8.GetBytes(value);
                UInt(checked((uint)utf8.Length));
                _bytes.AddRange(utf8);
            }
            public byte[] ToArray() { return _bytes.ToArray(); }
        }
    

public static void ValidateCoverage(GameObject prefabRoot)
        {
            if (prefabRoot == null) throw new ArgumentNullException(nameof(prefabRoot));
            Component[] components = prefabRoot.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null)
                    throw new InvalidOperationException(
                        "Registered network prefab contains a missing script.");
                if (component is Transform || component is Collider ||
                    component is Rigidbody) continue;

                Type type = component.GetType();
                string typeName = type.FullName;
                bool presentation = PresentationComponentTypes.Contains(typeName);
                bool gameplay = !presentation &&
                    (GameplayComponentTypes.Contains(typeName) || HasSimConfigField(type));
                if (!gameplay && !presentation)
                    throw new InvalidOperationException(
                        "Registered network prefab component " + typeName +
                        " is unclassified; mark it gameplay or presentation.");

                if (!gameplay || CompositionOnlyComponentTypes.Contains(typeName))
                    continue;

                FieldInfo[] fields = SerializedFields(type);
                for (int f = 0; f < fields.Length; f++)
                {
                    FieldInfo field = fields[f];
                    string fieldName = typeName + "." + field.Name;
                    SimFieldAttribute classification =
                        (SimFieldAttribute)Attribute.GetCustomAttribute(
                            field, typeof(SimFieldAttribute), true);
                    if (classification != null)
                    {
                        if (classification.Classification == SimFieldClass.SimConfig &&
                            !CanEncode(field.FieldType))
                            throw new InvalidOperationException(
                                "Serialized SimConfig field " + fieldName +
                                " has no canonical codec.");
                        continue;
                    }
                    if (ExcludedGameplayFields.Contains(fieldName)) continue;
                    throw new InvalidOperationException(
                        "Serialized gameplay field " + fieldName +
                        " is unclassified; add SimField metadata or an explicit exclusion.");
                }
            }
        }


static FieldInfo[] SerializedFields(Type type)
        {
            FieldInfo[] all = type.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var fields = new List<FieldInfo>();
            for (int i = 0; i < all.Length; i++)
            {
                FieldInfo field = all[i];
                if (field.IsStatic || field.IsNotSerialized) continue;
                if (field.IsPublic ||
                    Attribute.IsDefined(field, typeof(SerializeField), true))
                    fields.Add(field);
            }
            return fields.ToArray();
        }

        static bool HasSimConfigField(Type type) =>
            SerializedSimConfigFields(type).Count > 0;


static List<FieldInfo> CanonicalFields(Type type)
        {
            if (CompositionOnlyComponentTypes.Contains(type.FullName))
                return new List<FieldInfo>();
            return SerializedSimConfigFields(type);
        }

        static bool CanEncode(Type type)
        {
            if (type.IsEnum || type == typeof(bool) || type == typeof(byte) ||
                type == typeof(short) || type == typeof(ushort) ||
                type == typeof(int) || type == typeof(uint) ||
                type == typeof(long) || type == typeof(ulong) ||
                type == typeof(float) || type == typeof(double) ||
                type == typeof(string) || type == typeof(Vector2) ||
                type == typeof(Vector3) || type == typeof(Quaternion) ||
                typeof(UnityEngine.Object).IsAssignableFrom(type))
                return true;
            return type.IsArray && CanEncode(type.GetElementType());
        }
}
}
