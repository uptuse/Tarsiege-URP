using System;
using Tarsiege.Simulation;
using Unity.Netcode;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Wire adapter for <see cref="PlayerCommandPacket"/>. The RPC parameter type.
    ///
    /// <para>WHY AN EXPLICIT SERIALIZER RATHER THAN LETTING NETCODE TAKE THE STRUCT. Netcode
    /// serializes an unmanaged struct parameter by its MEMORY LAYOUT, padding included. That is
    /// fast and it is wrong for a §C8 message: padding bytes are chosen by the runtime, so two
    /// conforming builds can put different bytes on the wire for identical inputs — the same
    /// class of hazard §C8 rules out when it forbids hashing "platform-specific collider
    /// artifacts". Routing through <see cref="PlayerCommandPacketCodec"/> makes the 61 bytes the
    /// ONLY encoding, which is what "canonical serialization" means.</para>
    ///
    /// <para>IT ALSO DECIDES WHAT THE MESSAGE FINGERPRINT BECOMES, and that is not incidental.
    /// A2-006 hashes the DECLARED PARAMETER TYPE LIST, so the RPC's golden row records
    /// <c>params=PlayerCommandPacketMessage;RpcParams</c> — one named type — rather than the
    /// pre-D-1 <c>params=uint;float;float;bool;bool;bool;float;float;byte;byte;RpcParams</c>. A
    /// future field added INSIDE the packet therefore does NOT move the message fingerprint; it
    /// moves <c>PlayerCommandPacketCodec.ByteSize</c> and the packet's <c>field</c> lines
    /// instead. Both are surface atoms, so nothing escapes the gate — but a reviewer expecting
    /// the message row to move will be looking at the wrong line.</para>
    /// </summary>
    public struct PlayerCommandPacketMessage : INetworkSerializable
    {
        public PlayerCommandPacket Packet;

        /// <summary>
        /// Set by <see cref="NetworkSerialize{T}"/> on READ when the payload could not be
        /// decoded. The reader cannot refuse — <see cref="INetworkSerializable"/> has no failure
        /// channel and throwing would raise on the transport path, which is exactly the
        /// denial-of-service primitive §C16's ingress discipline exists to avoid. So the failure
        /// is DATA, carried to the caller, which rejects with a code.
        /// </summary>
        public SimDiagnosticCode DecodeCode;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            // A fixed 61-byte window on the stack. No allocation on either path, and no length
            // prefix a sender could inflate: the size is a constant of this build.
            Span<byte> bytes = stackalloc byte[PlayerCommandPacketCodec.ByteSize];

            if (serializer.IsWriter)
            {
                PlayerCommandPacketCodec.Serialize(Packet, bytes);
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

            if (!PlayerCommandPacketCodec.TryDeserialize(bytes, out Packet, out DecodeCode))
                Packet = default;
        }
    }
}
