using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace Tarsiege.Simulation
{
    public enum SimulationContentKind : ushort
    {
        Armor = 1,
        Weapon = 2,
        Pack = 3,
        MovementTuning = 4,
        PhysicsSettings = 5,
        MapColliderRevision = 6,
        NetworkPrefab = 7,
        EntityPolicy = 8,
        // Protocol v3 (catalog #112 kind-migrate): the Unclassified ratchet's forced
        // conversation, adversarially approved 2026-08-02.
        Vehicle = 9,
        TurretBarrel = 10
    }

    public readonly struct SimulationContentEntry
    {
        public readonly StableContentId Id;
        public readonly SimulationContentKind Kind;
        public readonly ushort SchemaVersion;
        [SimField(SimFieldClass.SimConfig)]
        readonly byte[] _canonicalPayload;

        public SimulationContentEntry(
            StableContentId id,
            SimulationContentKind kind,
            ushort schemaVersion,
            ReadOnlySpan<byte> canonicalPayload)
        {
            if (!Enum.IsDefined(typeof(SimulationContentKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (schemaVersion == 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));

            Id = id;
            Kind = kind;
            SchemaVersion = schemaVersion;
            _canonicalPayload = canonicalPayload.ToArray();
        }

        public ReadOnlySpan<byte> CanonicalPayload =>
            _canonicalPayload ?? Array.Empty<byte>();
    }

    public sealed class SimulationContentManifest
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationContentEntry[] _entries;

        public ushort FormatVersion { get; }
        public ContentHash256 Hash { get; }
        public IReadOnlyList<SimulationContentEntry> Entries => _entries;

        internal SimulationContentManifest(
            ushort formatVersion,
            SimulationContentEntry[] entries,
            ContentHash256 hash)
        {
            FormatVersion = formatVersion;
            _entries = entries;
            Hash = hash;
        }
    }

    public sealed class SimulationContentManifestBuilder
    {
        public const ushort CurrentFormatVersion = 1;

        [SimField(SimFieldClass.SimConfig)]
        readonly List<SimulationContentEntry> _entries = new List<SimulationContentEntry>();
        [SimField(SimFieldClass.SimConfig)]
        readonly HashSet<uint> _ids = new HashSet<uint>();

        public void Add(in SimulationContentEntry entry)
        {
            if (!_ids.Add(entry.Id.Value))
                throw new InvalidOperationException($"Duplicate simulation content ID {entry.Id.Value}.");
            _entries.Add(entry);
        }

        public SimulationContentManifest Build()
        {
            SimulationContentEntry[] sorted = _entries.ToArray();
            Array.Sort(sorted, (left, right) => left.Id.CompareTo(right.Id));

            var bytes = new List<byte>(128);
            AppendUInt16(bytes, CurrentFormatVersion);
            AppendUInt16(bytes, SimulationProtocol.Version);
            AppendUInt32(bytes, DeterministicRng.AlgorithmVersion);
            AppendUInt32(bytes, checked((uint)sorted.Length));

            for (int i = 0; i < sorted.Length; i++)
            {
                SimulationContentEntry entry = sorted[i];
                AppendUInt32(bytes, entry.Id.Value);
                AppendUInt16(bytes, (ushort)entry.Kind);
                AppendUInt16(bytes, entry.SchemaVersion);
                AppendUInt32(bytes, checked((uint)entry.CanonicalPayload.Length));
                ReadOnlySpan<byte> payload = entry.CanonicalPayload;
                for (int p = 0; p < payload.Length; p++) bytes.Add(payload[p]);
            }

            byte[] digest;
            using (SHA256 sha = SHA256.Create())
                digest = sha.ComputeHash(bytes.ToArray());

            return new SimulationContentManifest(
                CurrentFormatVersion,
                sorted,
                HashFromDigest(digest));
        }

        static ContentHash256 HashFromDigest(byte[] digest)
        {
            if (digest == null || digest.Length != 32)
                throw new ArgumentException("SHA-256 digest must contain exactly 32 bytes.", nameof(digest));

            return new ContentHash256(
                ReadUInt64(digest, 0),
                ReadUInt64(digest, 8),
                ReadUInt64(digest, 16),
                ReadUInt64(digest, 24));
        }

        static ulong ReadUInt64(byte[] bytes, int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++)
                value |= (ulong)bytes[offset + i] << (i * 8);
            return value;
        }

        static void AppendUInt16(List<byte> bytes, ushort value)
        {
            bytes.Add((byte)value);
            bytes.Add((byte)(value >> 8));
        }

        static void AppendUInt32(List<byte> bytes, uint value)
        {
            bytes.Add((byte)value);
            bytes.Add((byte)(value >> 8));
            bytes.Add((byte)(value >> 16));
            bytes.Add((byte)(value >> 24));
        }
    }

    public enum NetworkDeliveryPolicy : byte
    {
        Unreliable = 1,
        UnreliableSequenced = 2,
        Reliable = 3,
        ReliableSequenced = 4
    }

    public readonly struct ProtocolMessageDescriptor
    {
        public readonly ushort MessageId;
        public readonly ushort SchemaVersion;
        public readonly uint MaximumSizeBytes;
        public readonly NetworkDeliveryPolicy Delivery;
        public readonly ulong SchemaFingerprint;

        public ProtocolMessageDescriptor(
            ushort messageId,
            ushort schemaVersion,
            uint maximumSizeBytes,
            NetworkDeliveryPolicy delivery,
            ulong schemaFingerprint)
        {
            if (messageId == 0) throw new ArgumentOutOfRangeException(nameof(messageId));
            if (schemaVersion == 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumSizeBytes == 0) throw new ArgumentOutOfRangeException(nameof(maximumSizeBytes));
            if (!Enum.IsDefined(typeof(NetworkDeliveryPolicy), delivery))
                throw new ArgumentOutOfRangeException(nameof(delivery));
            if (schemaFingerprint == 0)
                throw new ArgumentOutOfRangeException(nameof(schemaFingerprint));

            MessageId = messageId;
            SchemaVersion = schemaVersion;
            MaximumSizeBytes = maximumSizeBytes;
            Delivery = delivery;
            SchemaFingerprint = schemaFingerprint;
        }
    }

    public sealed class ProtocolMessageRegistry
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly SortedDictionary<ushort, ProtocolMessageDescriptor> _messages =
            new SortedDictionary<ushort, ProtocolMessageDescriptor>();

        public int Count => _messages.Count;

        public void Register(in ProtocolMessageDescriptor descriptor)
        {
            if (_messages.ContainsKey(descriptor.MessageId))
                throw new InvalidOperationException($"Duplicate protocol message ID {descriptor.MessageId}.");
            _messages.Add(descriptor.MessageId, descriptor);
        }

        public bool TryGet(ushort messageId, out ProtocolMessageDescriptor descriptor) =>
            _messages.TryGetValue(messageId, out descriptor);

        public ulong GoldenSchemaDigest()
        {
            var builder = new StateHashBuilder();
            builder.AppendUInt16(SimulationProtocol.Version);
            foreach (KeyValuePair<ushort, ProtocolMessageDescriptor> pair in _messages)
            {
                ProtocolMessageDescriptor descriptor = pair.Value;
                builder.AppendUInt16(descriptor.MessageId);
                builder.AppendUInt16(descriptor.SchemaVersion);
                builder.AppendUInt32(descriptor.MaximumSizeBytes);
                builder.AppendByte((byte)descriptor.Delivery);
                builder.AppendUInt64(descriptor.SchemaFingerprint);
            }
            return builder.Value;
        }
    }

    public sealed class StableIdRegistry<T>
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly Dictionary<uint, T> _entries = new Dictionary<uint, T>();

        public int Count => _entries.Count;

        public void Register(uint stableId, T value)
        {
            if (stableId == 0) throw new ArgumentOutOfRangeException(nameof(stableId));
            if (_entries.ContainsKey(stableId))
                throw new InvalidOperationException($"Duplicate stable ID {stableId}.");
            _entries.Add(stableId, value);
        }

        public bool TryGet(uint stableId, out T value) => _entries.TryGetValue(stableId, out value);
    }
}
