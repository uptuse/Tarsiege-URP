using System;
using Tarsiege.Simulation;
using Unity.Netcode;

namespace Tarsiege.Networking
{
    public struct BaselineFullMessage : INetworkSerializable
    {
        public AvatarBaselineFull Baseline;
        public SimDiagnosticCode DecodeCode;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            Span<byte> bytes = stackalloc byte[AvatarBaselineFullCodec.ByteSize];
            if (serializer.IsWriter)
            {
                AvatarBaselineFullCodec.Serialize(Baseline).CopyTo(bytes);
                for (int i = 0; i < bytes.Length; i++)
                {
                    byte value = bytes[i];
                    serializer.SerializeValue(ref value);
                }
                DecodeCode = SimDiagnosticCode.None;
                return;
            }

            for (int i = 0; i < bytes.Length; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }
            if (!AvatarBaselineFullCodec.TryDeserialize(
                    bytes, out Baseline, out DecodeCode))
                Baseline = default;
        }
    }

    public struct StateDeltaMessage : INetworkSerializable
    {
        public AvatarStateDelta Delta;
        public SimDiagnosticCode DecodeCode;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            Span<byte> bytes = stackalloc byte[AvatarStateDeltaCodec.MaxByteSize];
            if (serializer.IsWriter)
            {
                byte[] encoded = AvatarStateDeltaCodec.Serialize(Delta);
                encoded.CopyTo(bytes);
                for (int i = 0; i < encoded.Length; i++)
                {
                    byte value = bytes[i];
                    serializer.SerializeValue(ref value);
                }
                DecodeCode = SimDiagnosticCode.None;
                return;
            }

            // Read the fixed header first. PayloadLength is the last two header bytes.
            for (int i = 0; i < 37; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }

            int payloadLength = bytes[35] | bytes[36] << 8;
            if (payloadLength < 0 ||
                payloadLength > AvatarBaselineComponentLayout.FullPayloadSize)
            {
                Delta = default;
                DecodeCode = SimDiagnosticCode.BaselineInvalid;
                return;
            }

            int totalLength = 37 + payloadLength;
            for (int i = 37; i < totalLength; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }

            if (!AvatarStateDeltaCodec.TryDeserialize(
                    bytes.Slice(0, totalLength), out Delta, out DecodeCode))
                Delta = default;
        }
    }

    public struct BaselineControlMessage : INetworkSerializable
    {
        public BaselineControl Control;
        public SimDiagnosticCode DecodeCode;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            Span<byte> bytes = stackalloc byte[BaselineControlCodec.ByteSize];
            if (serializer.IsWriter)
            {
                BaselineControlCodec.Serialize(Control).CopyTo(bytes);
                for (int i = 0; i < bytes.Length; i++)
                {
                    byte value = bytes[i];
                    serializer.SerializeValue(ref value);
                }
                DecodeCode = SimDiagnosticCode.None;
                return;
            }

            for (int i = 0; i < bytes.Length; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }

            if (!BaselineControlCodec.TryDeserialize(
                    bytes, out Control, out DecodeCode))
                Control = default;
        }
    }
}
