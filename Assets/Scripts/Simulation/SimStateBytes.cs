using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Thrown when a captured payload carries a schema version this build cannot decode.
    ///
    /// §C6 requires "schema upgrade/rejection behaviour are defined". Rejection needs a version to
    /// reject, and the existing capture protocol has none — <c>IComponentStateAdapter.Restore</c>
    /// receives raw bytes with no header, so <c>PlayerMovementStateCodec.Deserialize</c> can only
    /// reject a wrong LENGTH, which silently accepts any same-size layout change. Every C3 codec
    /// therefore writes a two-byte schema version ahead of its payload.
    /// </summary>
    public sealed class SimStateSchemaException : Exception
    {
        public string Component { get; }
        public ushort ExpectedVersion { get; }
        public ushort FoundVersion { get; }

        public SimStateSchemaException(string component, ushort expectedVersion, ushort foundVersion)
            : base($"{component} state schema version {foundVersion} is not supported by this " +
                   $"build (expected {expectedVersion}).")
        {
            Component = component ?? string.Empty;
            ExpectedVersion = expectedVersion;
            FoundVersion = foundVersion;
        }
    }

    /// <summary>
    /// Little-endian, bit-exact primitives shared by every §C6 component state codec.
    /// Floats go through <see cref="BitConverter.SingleToInt32Bits"/> so a captured NaN payload
    /// round-trips to the same NaN — quantization belongs in AppendDiagnostic, never in a codec.
    /// </summary>
    public static class SimStateBytes
    {
        /// <summary>Bytes every codec spends on its schema-version header.</summary>
        public const int HeaderSize = 2;

        public static void WriteHeader(byte[] bytes, ref int offset, ushort schemaVersion)
        {
            if (schemaVersion == 0)
                throw new ArgumentOutOfRangeException(
                    nameof(schemaVersion), "State schema version zero is reserved.");
            WriteUInt16(bytes, ref offset, schemaVersion);
        }

        /// <summary>
        /// Reads and validates the schema header. Throws <see cref="SimStateSchemaException"/>
        /// rather than returning a bool: a caller that can ignore an unknown schema will, and a
        /// silently-skipped restore is exactly the failure §C10 contract 1 exists to catch.
        /// </summary>
        public static void ReadHeader(
            ReadOnlySpan<byte> bytes, ref int offset, ushort expectedVersion, string component)
        {
            ushort found = ReadUInt16(bytes, ref offset);
            if (found != expectedVersion)
                throw new SimStateSchemaException(component, expectedVersion, found);
        }

        public static void RequireLength(ReadOnlySpan<byte> bytes, int expected, string component)
        {
            if (bytes.Length != expected)
                throw new ArgumentException(
                    $"{component} state must contain {expected} bytes, got {bytes.Length}.",
                    nameof(bytes));
        }

        public static void RequireWritten(int offset, int expected, string component)
        {
            if (offset != expected)
                throw new InvalidOperationException(
                    $"{component} codec wrote {offset}, expected {expected} bytes.");
        }

        public static void WriteByte(byte[] bytes, ref int offset, byte value) =>
            bytes[offset++] = value;

        public static byte ReadByte(ReadOnlySpan<byte> bytes, ref int offset) =>
            bytes[offset++];

        public static void WriteUInt16(byte[] bytes, ref int offset, ushort value)
        {
            bytes[offset++] = (byte)value;
            bytes[offset++] = (byte)(value >> 8);
        }

        public static ushort ReadUInt16(ReadOnlySpan<byte> bytes, ref int offset)
        {
            ushort value = (ushort)(bytes[offset] | bytes[offset + 1] << 8);
            offset += 2;
            return value;
        }

        public static void WriteInt32(byte[] bytes, ref int offset, int value) =>
            WriteUInt32(bytes, ref offset, unchecked((uint)value));

        public static int ReadInt32(ReadOnlySpan<byte> bytes, ref int offset) =>
            unchecked((int)ReadUInt32(bytes, ref offset));

        public static void WriteUInt32(byte[] bytes, ref int offset, uint value)
        {
            bytes[offset++] = (byte)value;
            bytes[offset++] = (byte)(value >> 8);
            bytes[offset++] = (byte)(value >> 16);
            bytes[offset++] = (byte)(value >> 24);
        }

        public static uint ReadUInt32(ReadOnlySpan<byte> bytes, ref int offset)
        {
            uint value = bytes[offset] |
                         (uint)bytes[offset + 1] << 8 |
                         (uint)bytes[offset + 2] << 16 |
                         (uint)bytes[offset + 3] << 24;
            offset += 4;
            return value;
        }

        public static void WriteInt64(byte[] bytes, ref int offset, long value) =>
            WriteUInt64(bytes, ref offset, unchecked((ulong)value));

        public static long ReadInt64(ReadOnlySpan<byte> bytes, ref int offset) =>
            unchecked((long)ReadUInt64(bytes, ref offset));

        public static void WriteUInt64(byte[] bytes, ref int offset, ulong value)
        {
            for (int i = 0; i < 8; i++) bytes[offset++] = (byte)(value >> (i * 8));
        }

        public static ulong ReadUInt64(ReadOnlySpan<byte> bytes, ref int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++) value |= (ulong)bytes[offset + i] << (i * 8);
            offset += 8;
            return value;
        }

        public static void WriteSingle(byte[] bytes, ref int offset, float value) =>
            WriteInt32(bytes, ref offset, BitConverter.SingleToInt32Bits(value));

        public static float ReadSingle(ReadOnlySpan<byte> bytes, ref int offset) =>
            BitConverter.Int32BitsToSingle(ReadInt32(bytes, ref offset));

        public static void WriteDouble(byte[] bytes, ref int offset, double value) =>
            WriteInt64(bytes, ref offset, BitConverter.DoubleToInt64Bits(value));

        public static double ReadDouble(ReadOnlySpan<byte> bytes, ref int offset) =>
            BitConverter.Int64BitsToDouble(ReadInt64(bytes, ref offset));

        public static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        public static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
