using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// GroundProbe contributes a schema slot but no mutable payload. Every gameplay
    /// result is recomputed at the start of PlayerMotor.Tick; smoothed normal is
    /// presentation-only. Keeping ID 2 in the aggregate makes that decision explicit.
    /// </summary>
    public readonly struct GroundProbeState
    {
        public const ushort CurrentSchemaVersion = 1;

        public StateValidationResult Validate() =>
            StateValidationResult.Valid;

        public void AppendExact(ref StateHashBuilder builder) { }
        public void AppendDiagnostic(ref StateHashBuilder builder) { }
    }

    public static class GroundProbeStateCodec
    {
        public const string ComponentName = "GroundProbe";
        public const int ByteSize = SimStateBytes.HeaderSize;

        public static byte[] Serialize(in GroundProbeState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(
                bytes, ref offset, GroundProbeState.CurrentSchemaVersion);
            SimStateBytes.RequireWritten(offset, ByteSize, ComponentName);
            return bytes;
        }

        public static GroundProbeState Deserialize(ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes,
                ref offset,
                GroundProbeState.CurrentSchemaVersion,
                ComponentName);
            return default;
        }
    }
}
