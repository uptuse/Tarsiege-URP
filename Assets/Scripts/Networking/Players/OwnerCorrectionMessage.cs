using System;
using Tarsiege.Simulation;
using Unity.Netcode;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Wire adapter for <see cref="OwnerCorrection"/>. The
    /// <c>NetworkPlayerOwnership.OwnerCorrectionRpc</c> parameter type.
    ///
    /// <para><b>WHY THE PAYLOAD LIVES IN Tarsiege.Simulation AND THE WRAPPER LIVES HERE.</b> Two
    /// constraints meet at this type. <c>Tarsiege.Simulation</c> declares
    /// <c>noEngineReferences: true</c>, so it cannot implement Unity.Netcode's
    /// <see cref="INetworkSerializable"/> without inverting §C1's one-way assembly dependency. And
    /// A2-007's <c>wire_size</c> refuses any RPC parameter type absent from
    /// <c>Tools/boundary/a2/codec-sizes.tsv</c> — "an unknown type is an ERROR, not a zero" — so
    /// the RPC cannot take a bare <c>byte[]</c> either. A named wrapper in Networking is the one
    /// shape that is both serializable by Netcode and sizeable by the gate.
    /// <see cref="PlayerCommandPacketMessage"/> is the worked precedent and this file mirrors
    /// it.</para>
    ///
    /// <para><b>WHY AN EXPLICIT SERIALIZER RATHER THAN LETTING NETCODE TAKE THE STRUCT.</b> Netcode
    /// serializes an unmanaged struct parameter by its MEMORY LAYOUT, padding included. That is
    /// fast and it is wrong for a §C8 message: padding bytes are chosen by the runtime, so two
    /// conforming builds can put different bytes on the wire for identical inputs. Routing through
    /// <see cref="OwnerCorrectionCodec"/> makes the 85 bytes the ONLY encoding, which is what
    /// "canonical serialization" means.</para>
    ///
    /// <para><b>IT ALSO DECIDES WHAT THE MESSAGE FINGERPRINT BECOMES.</b> A2-006 hashes the
    /// DECLARED PARAMETER TYPE LIST, so the RPC's surface row records
    /// <c>params=OwnerCorrectionMessage</c> — one named type. A future field added INSIDE the
    /// correction therefore does NOT move the message fingerprint; it moves
    /// <c>OwnerCorrectionCodec.ByteSize</c> and the struct's <c>field</c> lines instead. Both are
    /// surface atoms, so nothing escapes the gate — but a reviewer expecting the message row to
    /// move would be looking at the wrong line.</para>
    ///
    /// <para><b>D-3a: NOTHING SENDS ONE.</b> No live code path constructs this type. It is built
    /// by tests, and by the D-3b activation bundle when that lands.</para>
    /// </summary>
    public struct OwnerCorrectionMessage : INetworkSerializable
    {
        public OwnerCorrection Correction;

        /// <summary>
        /// Set by <see cref="NetworkSerialize{T}"/> on READ when the payload could not be decoded.
        /// The reader cannot refuse — <see cref="INetworkSerializable"/> has no failure channel and
        /// throwing would raise on the transport path, which is exactly the denial-of-service
        /// primitive §C16's ingress discipline exists to avoid. So the failure is DATA, carried to
        /// the caller, which rejects with a code.
        /// </summary>
        public SimDiagnosticCode DecodeCode;

        /// <summary>
        /// On a failed read, the dotted validation code
        /// <see cref="OwnerCorrectionCodec.TryDeserialize"/> returned — which of the three checks
        /// refused. <see cref="DecodeCode"/> is <c>CommandRangeInvalid</c> for all three (OQ-6
        /// fixed the code set at M3), so without this field the three causes would be one counter
        /// and no diagnosis.
        /// </summary>
        public string DecodeValidationCode;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            // A fixed 85-byte window. No length prefix a sender could inflate: the size is a
            // constant of this build, and a payload of any other length is refused by the codec.
            Span<byte> bytes = stackalloc byte[OwnerCorrectionCodec.ByteSize];

            if (serializer.IsWriter)
            {
                OwnerCorrectionCodec.Serialize(Correction).CopyTo(bytes);
                for (int i = 0; i < bytes.Length; i++)
                {
                    byte value = bytes[i];
                    serializer.SerializeValue(ref value);
                }
                DecodeCode = SimDiagnosticCode.None;
                DecodeValidationCode = string.Empty;
                return;
            }

            for (int i = 0; i < bytes.Length; i++)
            {
                byte value = 0;
                serializer.SerializeValue(ref value);
                bytes[i] = value;
            }

            OwnerCorrectionParseResult parsed = OwnerCorrectionCodec.TryDeserialize(bytes);
            if (parsed.Accepted)
            {
                Correction = parsed.Correction;
                DecodeCode = SimDiagnosticCode.None;
                DecodeValidationCode = string.Empty;
                return;
            }

            Correction = default;
            DecodeCode = parsed.Code;
            DecodeValidationCode = parsed.ValidationCode;
        }
    }
}
