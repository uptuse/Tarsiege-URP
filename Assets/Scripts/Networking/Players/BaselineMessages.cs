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
#if UNITY_INCLUDE_TESTS
        /// <summary>Test-only: the raw bytes the reader consumed, for seam diffing.</summary>
        public byte[] DebugReceivedBytes;
#endif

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
            //
            // The header size is DERIVED, never a literal: a hard-coded 37 here silently
            // survived the v13 bump (PitchUnits widened the delta header to 39), which made
            // this reader parse two mid-struct bytes as PayloadLength and reject EVERY
            // delta as baseline_invalid — remotes then updated only on periodic fulls.
            // The codec's MaxByteSize is header + FullPayloadSize by construction, so this
            // stays correct across any future layout change without a second edit site.
            int headerSize =
                AvatarStateDeltaCodec.MaxByteSize -
                AvatarBaselineComponentLayout.FullPayloadSize;
            for (int i = 0; i < headerSize; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }

            int payloadLength = bytes[headerSize - 2] | bytes[headerSize - 1] << 8;
            if (payloadLength < 0 ||
                payloadLength > AvatarBaselineComponentLayout.FullPayloadSize)
            {
                Delta = default;
                DecodeCode = SimDiagnosticCode.BaselineInvalid;
                return;
            }

            // Payload lands AFTER the header. Using a literal here (the v13 fix landed on the
            // header loop above but not on this one) kept the stream in sync — the reader still
            // consumed headerSize + payloadLength bytes — while writing the payload two bytes
            // left, clobbering the PayloadLength field and handing the codec a slice two bytes
            // short. Same derived headerSize, one source of truth.
            int totalLength = headerSize + payloadLength;
            for (int i = headerSize; i < totalLength; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }

#if UNITY_INCLUDE_TESTS
            DebugReceivedBytes = bytes.Slice(0, totalLength).ToArray();
#endif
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
