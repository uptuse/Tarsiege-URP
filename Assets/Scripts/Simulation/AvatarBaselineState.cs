using System;

namespace Tarsiege.Simulation
{
    public enum BaselineControlOperation : byte
    {
        RequestFull = 1,
        AppliedAck = 2
    }

    public struct AvatarBaselineFull
    {
        public const ushort CurrentSchemaVersion = 1;

        [SimField(SimFieldClass.SimState)] public ulong EntityId;
        [SimField(SimFieldClass.SimState)] public uint AuthoritativeTick;
        [SimField(SimFieldClass.SimState)] public uint Generation;
        [SimField(SimFieldClass.SimState)] public ulong LayoutFingerprint;
        [SimField(SimFieldClass.SimConfig)] public uint ArmourManifestContentId;
        [SimField(SimFieldClass.SimConfig)] public byte WeaponCount;
        [SimField(SimFieldClass.SimConfig)] public uint Weapon0;
        [SimField(SimFieldClass.SimConfig)] public uint Weapon1;
        [SimField(SimFieldClass.SimConfig)] public uint Weapon2;
        [SimField(SimFieldClass.SimConfig)] public uint Weapon3;
        [SimField(SimFieldClass.SimState)] public float HeadingDegrees;
        [SimField(SimFieldClass.SimState)] public byte ComponentMask;
        [SimField(SimFieldClass.SimState)] public byte[] ComponentPayloads;

        public StateValidationResult Validate()
        {
            if (EntityId == 0UL) return StateValidationResult.Invalid("baseline.zero_entity");
            if (Generation == 0U) return StateValidationResult.Invalid("baseline.zero_generation");
            if (LayoutFingerprint == 0UL)
                return StateValidationResult.Invalid("baseline.zero_layout");
            if (ArmourManifestContentId == 0U)
                return StateValidationResult.Invalid("baseline.zero_armour");
            if (WeaponCount > 4)
                return StateValidationResult.Invalid("baseline.weapon_count");
            uint[] weapons = { Weapon0, Weapon1, Weapon2, Weapon3 };
            for (int i = 0; i < weapons.Length; i++)
            {
                bool occupied = i < WeaponCount;
                if (occupied == (weapons[i] == 0U))
                    return StateValidationResult.Invalid("baseline.weapon_zero_fill");
            }
            if (!SimStateBytes.IsFinite(HeadingDegrees) ||
                HeadingDegrees < 0f || HeadingDegrees >= 360f)
                return StateValidationResult.Invalid("baseline.heading_range");
            if (ComponentMask != 0x7f)
                return StateValidationResult.Invalid("baseline.full_mask");
            if (!AvatarBaselineComponentLayout.ValidateFull(ComponentPayloads))
                return StateValidationResult.Invalid("baseline.component_payload");
            return StateValidationResult.Valid;
        }
    }

    public struct AvatarStateDelta
    {
        public const ushort CurrentSchemaVersion = 1;

        [SimField(SimFieldClass.SimState)] public ulong EntityId;
        [SimField(SimFieldClass.SimState)] public uint AuthoritativeTick;
        [SimField(SimFieldClass.SimState)] public uint Generation;
        [SimField(SimFieldClass.SimState)] public uint BaselineTick;
        [SimField(SimFieldClass.SimState)] public ulong LayoutFingerprint;
        [SimField(SimFieldClass.SimState)] public float HeadingDegrees;
        [SimField(SimFieldClass.SimState)] public byte ComponentMask;
        [SimField(SimFieldClass.SimState)] public ushort PayloadLength;
        [SimField(SimFieldClass.SimState)] public byte[] ComponentPayloads;

        public StateValidationResult Validate()
        {
            if (EntityId == 0UL) return StateValidationResult.Invalid("baseline.zero_entity");
            if (Generation == 0U) return StateValidationResult.Invalid("baseline.zero_generation");
            if (LayoutFingerprint == 0UL)
                return StateValidationResult.Invalid("baseline.zero_layout");
            if (!SimStateBytes.IsFinite(HeadingDegrees) ||
                HeadingDegrees < 0f || HeadingDegrees >= 360f)
                return StateValidationResult.Invalid("baseline.heading_range");
            if (ComponentMask == 0 || (ComponentMask & 0x80) != 0)
                return StateValidationResult.Invalid("baseline.delta_mask");
            if (ComponentPayloads == null || ComponentPayloads.Length != PayloadLength)
                return StateValidationResult.Invalid("baseline.delta_length");
            if (!AvatarBaselineComponentLayout.ValidateSparse(
                    ComponentMask, ComponentPayloads))
                return StateValidationResult.Invalid("baseline.component_payload");
            return StateValidationResult.Valid;
        }
    }

    public struct BaselineControl
    {
        public const ushort CurrentSchemaVersion = 1;

        [SimField(SimFieldClass.SimState)] public BaselineControlOperation Operation;
        [SimField(SimFieldClass.SimState)] public ulong EntityId;
        [SimField(SimFieldClass.SimState)] public uint Generation;
        [SimField(SimFieldClass.SimState)] public uint BaselineTick;

        public StateValidationResult Validate()
        {
            if (Operation != BaselineControlOperation.RequestFull &&
                Operation != BaselineControlOperation.AppliedAck)
                return StateValidationResult.Invalid("baseline.control_operation");
            if (EntityId == 0UL)
                return StateValidationResult.Invalid("baseline.zero_entity");
            if (Generation == 0U)
                return StateValidationResult.Invalid("baseline.zero_generation");
            return StateValidationResult.Valid;
        }
    }

    public static class AvatarBaselineFullCodec
    {
        public const int ByteSize = 667;

        public static byte[] Serialize(in AvatarBaselineFull state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new InvalidOperationException(
                    "Refusing to serialize invalid full baseline: " + validation.Code);

            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, AvatarBaselineFull.CurrentSchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.EntityId);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.AuthoritativeTick);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Generation);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.LayoutFingerprint);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.ArmourManifestContentId);
            SimStateBytes.WriteByte(bytes, ref offset, state.WeaponCount);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Weapon0);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Weapon1);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Weapon2);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Weapon3);
            SimStateBytes.WriteSingle(bytes, ref offset, state.HeadingDegrees);
            SimStateBytes.WriteByte(bytes, ref offset, state.ComponentMask);
            Buffer.BlockCopy(
                state.ComponentPayloads, 0, bytes, offset, state.ComponentPayloads.Length);
            offset += state.ComponentPayloads.Length;
            SimStateBytes.RequireWritten(offset, ByteSize, nameof(AvatarBaselineFull));
            return bytes;
        }

        public static bool TryDeserialize(
            ReadOnlySpan<byte> bytes,
            out AvatarBaselineFull state,
            out SimDiagnosticCode code)
        {
            state = default;
            code = SimDiagnosticCode.BaselineInvalid;
            if (bytes.Length != ByteSize) return false;
            try
            {
                int offset = 0;
                SimStateBytes.ReadHeader(
                    bytes, ref offset, AvatarBaselineFull.CurrentSchemaVersion,
                    nameof(AvatarBaselineFull));
                state.EntityId = SimStateBytes.ReadUInt64(bytes, ref offset);
                state.AuthoritativeTick = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.Generation = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.LayoutFingerprint = SimStateBytes.ReadUInt64(bytes, ref offset);
                state.ArmourManifestContentId = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.WeaponCount = SimStateBytes.ReadByte(bytes, ref offset);
                state.Weapon0 = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.Weapon1 = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.Weapon2 = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.Weapon3 = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.HeadingDegrees = SimStateBytes.ReadSingle(bytes, ref offset);
                state.ComponentMask = SimStateBytes.ReadByte(bytes, ref offset);
                state.ComponentPayloads = bytes.Slice(
                    offset, AvatarBaselineComponentLayout.FullPayloadSize).ToArray();
                offset += state.ComponentPayloads.Length;
                if (offset != ByteSize || !state.Validate().IsValid)
                {
                    state = default;
                    return false;
                }
                code = SimDiagnosticCode.None;
                return true;
            }
            catch (Exception)
            {
                state = default;
                return false;
            }
        }
    }

    public static class AvatarStateDeltaCodec
    {
        public const int MaxByteSize = 652;

        public static byte[] Serialize(in AvatarStateDelta state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new InvalidOperationException(
                    "Refusing to serialize invalid state delta: " + validation.Code);

            var bytes = new byte[MaxByteSize -
                AvatarBaselineComponentLayout.FullPayloadSize + state.PayloadLength];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, AvatarStateDelta.CurrentSchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.EntityId);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.AuthoritativeTick);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Generation);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.BaselineTick);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.LayoutFingerprint);
            SimStateBytes.WriteSingle(bytes, ref offset, state.HeadingDegrees);
            SimStateBytes.WriteByte(bytes, ref offset, state.ComponentMask);
            SimStateBytes.WriteUInt16(bytes, ref offset, state.PayloadLength);
            Buffer.BlockCopy(
                state.ComponentPayloads, 0, bytes, offset, state.PayloadLength);
            offset += state.PayloadLength;
            SimStateBytes.RequireWritten(offset, bytes.Length, nameof(AvatarStateDelta));
            return bytes;
        }

        public static bool TryDeserialize(
            ReadOnlySpan<byte> bytes,
            out AvatarStateDelta state,
            out SimDiagnosticCode code)
        {
            state = default;
            code = SimDiagnosticCode.BaselineInvalid;
            if (bytes.Length < 37 || bytes.Length > MaxByteSize) return false;
            try
            {
                int offset = 0;
                SimStateBytes.ReadHeader(
                    bytes, ref offset, AvatarStateDelta.CurrentSchemaVersion,
                    nameof(AvatarStateDelta));
                state.EntityId = SimStateBytes.ReadUInt64(bytes, ref offset);
                state.AuthoritativeTick = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.Generation = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.BaselineTick = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.LayoutFingerprint = SimStateBytes.ReadUInt64(bytes, ref offset);
                state.HeadingDegrees = SimStateBytes.ReadSingle(bytes, ref offset);
                state.ComponentMask = SimStateBytes.ReadByte(bytes, ref offset);
                state.PayloadLength = SimStateBytes.ReadUInt16(bytes, ref offset);
                if (state.PayloadLength != bytes.Length - offset) return false;
                state.ComponentPayloads = bytes.Slice(offset, state.PayloadLength).ToArray();
                offset += state.PayloadLength;
                if (offset != bytes.Length || !state.Validate().IsValid)
                {
                    state = default;
                    return false;
                }
                code = SimDiagnosticCode.None;
                return true;
            }
            catch (Exception)
            {
                state = default;
                return false;
            }
        }
    }

    public static class BaselineControlCodec
    {
        public const int ByteSize = 19;

        public static byte[] Serialize(in BaselineControl state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new InvalidOperationException(
                    "Refusing to serialize invalid baseline control: " + validation.Code);

            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, BaselineControl.CurrentSchemaVersion);
            SimStateBytes.WriteByte(bytes, ref offset, (byte)state.Operation);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.EntityId);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.Generation);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.BaselineTick);
            SimStateBytes.RequireWritten(offset, ByteSize, nameof(BaselineControl));
            return bytes;
        }

        public static bool TryDeserialize(
            ReadOnlySpan<byte> bytes,
            out BaselineControl state,
            out SimDiagnosticCode code)
        {
            state = default;
            code = SimDiagnosticCode.BaselineInvalid;
            if (bytes.Length != ByteSize) return false;
            try
            {
                int offset = 0;
                SimStateBytes.ReadHeader(
                    bytes, ref offset, BaselineControl.CurrentSchemaVersion,
                    nameof(BaselineControl));
                state.Operation =
                    (BaselineControlOperation)SimStateBytes.ReadByte(bytes, ref offset);
                state.EntityId = SimStateBytes.ReadUInt64(bytes, ref offset);
                state.Generation = SimStateBytes.ReadUInt32(bytes, ref offset);
                state.BaselineTick = SimStateBytes.ReadUInt32(bytes, ref offset);
                if (offset != ByteSize || !state.Validate().IsValid)
                {
                    state = default;
                    return false;
                }
                code = SimDiagnosticCode.None;
                return true;
            }
            catch (Exception)
            {
                state = default;
                return false;
            }
        }
    }

    public static class AvatarBaselineComponentLayout
    {
        public static int ComponentCount => 7;
        public static int FullPayloadSize => 615;

        public static int SizeAt(int index)
        {
            switch (index)
            {
                case 0: return 77;
                case 1: return 2;
                case 2: return 39;
                case 3: return 27;
                case 4: return 31;
                case 5: return 72;
                case 6: return 367;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        public static int SparsePayloadSize(byte componentMask)
        {
            if (componentMask == 0 || (componentMask & 0x80) != 0) return -1;
            int total = 0;
            for (int component = 0; component < ComponentCount; component++)
                if ((componentMask & (1 << component)) != 0)
                    total += SizeAt(component);
            return total;
        }

        public static bool ValidateFull(byte[] payload)
        {
            if (payload == null || payload.Length != FullPayloadSize) return false;
            return ValidateSparse(0x7f, payload);
        }

        public static bool ValidateSparse(byte componentMask, byte[] payload)
        {
            int expected = SparsePayloadSize(componentMask);
            if (payload == null || expected < 0 || payload.Length != expected) return false;
            try
            {
                int offset = 0;
                for (int component = 0; component < ComponentCount; component++)
                {
                    if ((componentMask & (1 << component)) == 0) continue;
                    int size = SizeAt(component);
                    if (!ValidateComponent(component, payload.AsSpan(offset, size)))
                        return false;
                    offset += size;
                }
                return offset == payload.Length;
            }
            catch (Exception)
            {
                return false;
            }
        }

        static bool ValidateComponent(int component, ReadOnlySpan<byte> payload)
        {
            switch (component)
            {
                case 0:
                    return PlayerMovementStateCodec.Deserialize(payload).Validate().IsValid;
                case 1:
                    return GroundProbeStateCodec.Deserialize(payload).Validate().IsValid;
                case 2:
                    return EnergyPoolStateCodec.Deserialize(payload).Validate().IsValid;
                case 3:
                    return HealthStateCodec.Deserialize(payload).Validate().IsValid;
                case 4:
                    return WeaponControllerStateCodec.Deserialize(payload).Validate().IsValid;
                case 5:
                    return AmmoInventoryStateCodec.Deserialize(payload).Validate().IsValid;
                case 6:
                    return PackControllerStateCodec.Deserialize(payload).Validate().IsValid;
                default:
                    return false;
            }
        }
    }
}
