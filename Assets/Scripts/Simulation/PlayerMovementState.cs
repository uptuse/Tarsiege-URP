using System;

namespace Tarsiege.Simulation
{
    public struct PlayerMovementState
    {
        public const ushort CurrentSchemaVersion = 1;

        [SimField(SimFieldClass.SimState)] public SimVec3 Position;
        [SimField(SimFieldClass.SimState)] public SimVec3 PreviousPosition;
        [SimField(SimFieldClass.SimState)] public SimVec3 Velocity;
        [SimField(SimFieldClass.SimState)] public SimVec3 Acceleration;
        [SimField(SimFieldClass.SimState)] public long SimulationTick;
        [SimField(SimFieldClass.SimState)] public float DiveRamp;
        [SimField(SimFieldClass.SimState)] public float GroundExemptTimer;
        [SimField(SimFieldClass.SimState)] public float SkiExitTimer;
        [SimField(SimFieldClass.SimState)] public float ReattachTimer;
        [SimField(SimFieldClass.SimState)] public float LastLandingQuality;
        [SimField(SimFieldClass.SimState)] public bool WasGrounded;
        [SimField(SimFieldClass.SimState)] public bool Skiing;
        [SimField(SimFieldClass.SimState)] public bool Jetting;
        [SimField(SimFieldClass.SimState)] public bool Diving;
        [SimField(SimFieldClass.SimState)] public bool Attached;

        public StateValidationResult Validate()
        {
            if (!Finite(Position) || !Finite(PreviousPosition) ||
                !Finite(Velocity) || !Finite(Acceleration))
                return StateValidationResult.Invalid("movement.non_finite_vector");
            if (!Finite(DiveRamp) || !Finite(GroundExemptTimer) ||
                !Finite(SkiExitTimer) || !Finite(ReattachTimer) ||
                !Finite(LastLandingQuality))
                return StateValidationResult.Invalid("movement.non_finite_scalar");
            if (DiveRamp < 0f || DiveRamp > 1f)
                return StateValidationResult.Invalid("movement.dive_ramp_range");
            if (LastLandingQuality < 0f || LastLandingQuality > 1f)
                return StateValidationResult.Invalid("movement.landing_quality_range");
            if (SimulationTick < 0)
                return StateValidationResult.Invalid("movement.negative_tick");
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            AppendExact(builder: ref builder, Position);
            AppendExact(builder: ref builder, PreviousPosition);
            AppendExact(builder: ref builder, Velocity);
            AppendExact(builder: ref builder, Acceleration);
            builder.AppendInt64(SimulationTick);
            builder.AppendSingle(DiveRamp);
            builder.AppendSingle(GroundExemptTimer);
            builder.AppendSingle(SkiExitTimer);
            builder.AppendSingle(ReattachTimer);
            builder.AppendSingle(LastLandingQuality);
            AppendFlags(ref builder);
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            AppendQuantized(ref builder, Position, 0.01f);
            AppendQuantized(ref builder, PreviousPosition, 0.01f);
            AppendQuantized(ref builder, Velocity, 0.01f);
            AppendQuantized(ref builder, Acceleration, 0.05f);
            builder.AppendInt64(SimulationTick);
            builder.AppendQuantized(DiveRamp, 0.001f);
            builder.AppendQuantized(GroundExemptTimer, 0.001f);
            builder.AppendQuantized(SkiExitTimer, 0.001f);
            builder.AppendQuantized(ReattachTimer, 0.001f);
            builder.AppendQuantized(LastLandingQuality, 0.001f);
            AppendFlags(ref builder);
        }

        static void AppendExact(ref StateHashBuilder builder, SimVec3 value)
        {
            builder.AppendSingle(value.X);
            builder.AppendSingle(value.Y);
            builder.AppendSingle(value.Z);
        }

        static void AppendQuantized(ref StateHashBuilder builder, SimVec3 value, float quantum)
        {
            builder.AppendQuantized(value.X, quantum);
            builder.AppendQuantized(value.Y, quantum);
            builder.AppendQuantized(value.Z, quantum);
        }

        void AppendFlags(ref StateHashBuilder builder)
        {
            byte flags = 0;
            if (WasGrounded) flags |= 1 << 0;
            if (Skiing) flags |= 1 << 1;
            if (Jetting) flags |= 1 << 2;
            if (Diving) flags |= 1 << 3;
            if (Attached) flags |= 1 << 4;
            builder.AppendByte(flags);
        }

        static bool Finite(SimVec3 value) =>
            Finite(value.X) && Finite(value.Y) && Finite(value.Z);

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public static class PlayerMovementStateCodec
    {
        public const int ByteSize = 77;

        public static byte[] Serialize(in PlayerMovementState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            WriteVector(bytes, ref offset, state.Position);
            WriteVector(bytes, ref offset, state.PreviousPosition);
            WriteVector(bytes, ref offset, state.Velocity);
            WriteVector(bytes, ref offset, state.Acceleration);
            WriteInt64(bytes, ref offset, state.SimulationTick);
            WriteSingle(bytes, ref offset, state.DiveRamp);
            WriteSingle(bytes, ref offset, state.GroundExemptTimer);
            WriteSingle(bytes, ref offset, state.SkiExitTimer);
            WriteSingle(bytes, ref offset, state.ReattachTimer);
            WriteSingle(bytes, ref offset, state.LastLandingQuality);
            bytes[offset++] = PackFlags(state);
            if (offset != ByteSize)
                throw new InvalidOperationException($"Movement codec wrote {offset}, expected {ByteSize} bytes.");
            return bytes;
        }

        public static PlayerMovementState Deserialize(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length != ByteSize)
                throw new ArgumentException($"Movement state must contain {ByteSize} bytes.", nameof(bytes));

            int offset = 0;
            var state = new PlayerMovementState
            {
                Position = ReadVector(bytes, ref offset),
                PreviousPosition = ReadVector(bytes, ref offset),
                Velocity = ReadVector(bytes, ref offset),
                Acceleration = ReadVector(bytes, ref offset),
                SimulationTick = ReadInt64(bytes, ref offset),
                DiveRamp = ReadSingle(bytes, ref offset),
                GroundExemptTimer = ReadSingle(bytes, ref offset),
                SkiExitTimer = ReadSingle(bytes, ref offset),
                ReattachTimer = ReadSingle(bytes, ref offset),
                LastLandingQuality = ReadSingle(bytes, ref offset)
            };
            UnpackFlags(bytes[offset++], ref state);
            return state;
        }

        static byte PackFlags(in PlayerMovementState state)
        {
            byte flags = 0;
            if (state.WasGrounded) flags |= 1 << 0;
            if (state.Skiing) flags |= 1 << 1;
            if (state.Jetting) flags |= 1 << 2;
            if (state.Diving) flags |= 1 << 3;
            if (state.Attached) flags |= 1 << 4;
            return flags;
        }

        static void UnpackFlags(byte flags, ref PlayerMovementState state)
        {
            state.WasGrounded = (flags & (1 << 0)) != 0;
            state.Skiing = (flags & (1 << 1)) != 0;
            state.Jetting = (flags & (1 << 2)) != 0;
            state.Diving = (flags & (1 << 3)) != 0;
            state.Attached = (flags & (1 << 4)) != 0;
        }

        static void WriteVector(byte[] bytes, ref int offset, SimVec3 value)
        {
            WriteSingle(bytes, ref offset, value.X);
            WriteSingle(bytes, ref offset, value.Y);
            WriteSingle(bytes, ref offset, value.Z);
        }

        static SimVec3 ReadVector(ReadOnlySpan<byte> bytes, ref int offset) =>
            new SimVec3(
                ReadSingle(bytes, ref offset),
                ReadSingle(bytes, ref offset),
                ReadSingle(bytes, ref offset));

        static void WriteSingle(byte[] bytes, ref int offset, float value) =>
            WriteInt32(bytes, ref offset, BitConverter.SingleToInt32Bits(value));

        static float ReadSingle(ReadOnlySpan<byte> bytes, ref int offset) =>
            BitConverter.Int32BitsToSingle(ReadInt32(bytes, ref offset));

        static void WriteInt32(byte[] bytes, ref int offset, int value)
        {
            uint raw = unchecked((uint)value);
            bytes[offset++] = (byte)raw;
            bytes[offset++] = (byte)(raw >> 8);
            bytes[offset++] = (byte)(raw >> 16);
            bytes[offset++] = (byte)(raw >> 24);
        }

        static int ReadInt32(ReadOnlySpan<byte> bytes, ref int offset)
        {
            uint value = (uint)(bytes[offset++] |
                                bytes[offset++] << 8 |
                                bytes[offset++] << 16 |
                                bytes[offset++] << 24);
            return unchecked((int)value);
        }

        static void WriteInt64(byte[] bytes, ref int offset, long value)
        {
            ulong raw = unchecked((ulong)value);
            for (int i = 0; i < 8; i++)
                bytes[offset++] = (byte)(raw >> (i * 8));
        }

        static long ReadInt64(ReadOnlySpan<byte> bytes, ref int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++)
                value |= (ulong)bytes[offset++] << (i * 8);
            return unchecked((long)value);
        }
    }
}
