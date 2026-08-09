using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>One decoded adapter entry: which component, which schema, and its bytes.</summary>
    public readonly struct DivergenceState0Entry
    {
        public readonly ComponentTypeId ComponentType;
        public readonly ushort SchemaVersion;
        public readonly byte[] Payload;

        public DivergenceState0Entry(ComponentTypeId componentType, ushort schemaVersion, byte[] payload)
        {
            ComponentType = componentType;
            SchemaVersion = schemaVersion;
            Payload = payload ?? Array.Empty<byte>();
        }
    }

    /// <summary>The decoded tick-0 handoff blob.</summary>
    public readonly struct DivergenceState0
    {
        public readonly ushort FormatVersion;
        public readonly ushort ProtocolVersion;
        public readonly ulong ExactStateHash;
        public readonly DivergenceState0Entry[] Entries;

        public DivergenceState0(
            ushort formatVersion, ushort protocolVersion, ulong exactStateHash,
            DivergenceState0Entry[] entries)
        {
            FormatVersion = formatVersion;
            ProtocolVersion = protocolVersion;
            ExactStateHash = exactStateHash;
            Entries = entries ?? Array.Empty<DivergenceState0Entry>();
        }
    }

    /// <summary>
    /// The byte format of <c>state0.bin</c>, the identical initial aggregate both divergence
    /// processes start from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY A BLOB AT ALL. <c>docs/MULTIPLAYER_C_EXECUTION_MAP.md</c> §4.2 calls identical
    /// initial state <i>"the part that is usually wrong"</i>: process A writes
    /// <c>CaptureAll()</c> at tick 0 and process B <c>RestoreAll</c>s it before its first
    /// tick, because without that, any measured divergence is contaminated by placement and
    /// the harness measures the spawn allocator instead of the motor.
    /// </para>
    /// <para>
    /// WHAT THE FORMAT ADDS ON TOP OF <c>CaptureAll()</c>. That call returns
    /// <c>byte[][]</c> — payloads with no identity. Restoring those into a registry with a
    /// different adapter set silently puts one component's bytes into another, and the
    /// resulting divergence looks like a physics result. So each entry carries its
    /// <c>ComponentTypeId</c> and <c>SchemaVersion</c>, the ids must be strictly ascending
    /// (<c>Seal()</c> sorts by id, so a violation proves the writer never sealed), and the
    /// payload region is hashed.
    /// </para>
    /// <para>
    /// NOT A PROTOCOL, AND DELIBERATELY NOT IN THE SIMULATION ASSEMBLY. This never crosses a
    /// network and is not part of §C8's compatibility surface: it is written and read by two
    /// processes from ONE build artifact. It lives in <c>Networking/Evidence/</c> rather than
    /// in <c>Assets/Scripts/Simulation/</c> for two reasons, and the second is the binding
    /// one. First, §C5 puts "write a file" outside the simulation, and putting
    /// <c>File.WriteAllBytes</c> next to <c>CaptureAll</c> would be the smallest possible
    /// version of the mistake the boundary exists to prevent — committed inside the harness
    /// that measures whether the boundary works. Second, every <c>const</c> under
    /// <c>Assets/Scripts/Simulation/</c> is an A2-006 protocol-surface line the moment it is
    /// written, and the constants below (magic, format version, size caps) would have spent
    /// five atoms on a format that is not a protocol. D-3 ledger row H requires this work to
    /// move the surface by zero lines.
    /// </para>
    /// </remarks>
    public static class DivergenceState0Codec
    {
        /// <summary>"TSD0" little-endian — a stale or foreign file fails on byte one.</summary>
        public const uint Magic = 0x30445354;

        public const ushort CurrentFormatVersion = 1;

        /// <summary>Refusal ceilings. A blob past either of these is corrupt, not large.</summary>
        public const int MaxTotalBytes = 8 * 1024 * 1024;

        public const int MaxEntries = 4096;

        const int HeaderBytes = 28;      // magic 4 + format 2 + protocol 2 + count 4 + exact 8 + payload 8
        const int EntryHeaderBytes = 10; // componentType 4 + schemaVersion 2 + length 4

        /// <summary>
        /// Encodes a sealed registry's capture. <paramref name="componentTypes"/>,
        /// <paramref name="schemaVersions"/> and <paramref name="payloads"/> are parallel and
        /// come straight off one <c>ComposedStateAdapterRegistry</c>.
        /// </summary>
        public static byte[] Encode(
            ComponentTypeId[] componentTypes,
            ushort[] schemaVersions,
            byte[][] payloads,
            ulong exactStateHash,
            ushort protocolVersion)
        {
            if (componentTypes == null) throw new ArgumentNullException(nameof(componentTypes));
            if (schemaVersions == null) throw new ArgumentNullException(nameof(schemaVersions));
            if (payloads == null) throw new ArgumentNullException(nameof(payloads));
            if (componentTypes.Length != schemaVersions.Length || componentTypes.Length != payloads.Length)
                throw new ArgumentException("Component identity and payload arrays must be the same length.");
            if (componentTypes.Length == 0)
                throw new ArgumentException("Refusing to write an empty aggregate: an empty state0 blob would " +
                                            "make two processes agree trivially.", nameof(payloads));
            if (componentTypes.Length > MaxEntries)
                throw new ArgumentException("Too many entries: " + componentTypes.Length, nameof(payloads));

            int total = HeaderBytes;
            for (int i = 0; i < payloads.Length; i++)
            {
                if (payloads[i] == null) throw new ArgumentException("Payload " + i + " is null.", nameof(payloads));
                if (i > 0 && componentTypes[i].Value <= componentTypes[i - 1].Value)
                    throw new ArgumentException(
                        "Component ids are not strictly ascending at index " + i + " — the registry was never " +
                        "sealed, so the two processes did not agree on capture order before this blob was written.",
                        nameof(componentTypes));
                total += EntryHeaderBytes + payloads[i].Length;
                if (total > MaxTotalBytes)
                    throw new ArgumentException("Encoded blob exceeds " + MaxTotalBytes + " bytes.", nameof(payloads));
            }

            var buffer = new byte[total];
            int offset = 0;
            WriteUInt32(buffer, ref offset, Magic);
            WriteUInt16(buffer, ref offset, CurrentFormatVersion);
            WriteUInt16(buffer, ref offset, protocolVersion);
            WriteUInt32(buffer, ref offset, (uint)componentTypes.Length);
            WriteUInt64(buffer, ref offset, exactStateHash);
            int payloadHashOffset = offset;
            WriteUInt64(buffer, ref offset, 0UL); // filled in below

            int payloadRegionStart = offset;
            for (int i = 0; i < payloads.Length; i++)
            {
                WriteUInt32(buffer, ref offset, componentTypes[i].Value);
                WriteUInt16(buffer, ref offset, schemaVersions[i]);
                WriteUInt32(buffer, ref offset, (uint)payloads[i].Length);
                Buffer.BlockCopy(payloads[i], 0, buffer, offset, payloads[i].Length);
                offset += payloads[i].Length;
            }

            ulong payloadHash = Fnv1a(buffer, payloadRegionStart, offset - payloadRegionStart);
            int rewrite = payloadHashOffset;
            WriteUInt64(buffer, ref rewrite, payloadHash);
            return buffer;
        }

        /// <summary>
        /// Decodes a blob. <b>Never throws</b> — a stale, truncated or foreign file must
        /// produce a named refusal, because an exception in the reading path is
        /// indistinguishable from a determinism failure at first-differing-tick 0.
        /// </summary>
        public static bool TryDecode(byte[] bytes, out DivergenceState0 state, out string error)
        {
            state = default;
            if (bytes == null) { error = "no bytes"; return false; }
            if (bytes.Length < HeaderBytes)
            {
                error = "blob is " + bytes.Length + " bytes, shorter than the " + HeaderBytes + "-byte header";
                return false;
            }
            if (bytes.Length > MaxTotalBytes)
            {
                error = "blob is " + bytes.Length + " bytes, past the " + MaxTotalBytes + "-byte ceiling";
                return false;
            }

            int offset = 0;
            uint magic = ReadUInt32(bytes, ref offset);
            if (magic != Magic)
            {
                error = "magic 0x" + magic.ToString("x8", CultureInfo.InvariantCulture) +
                        " is not 0x" + Magic.ToString("x8", CultureInfo.InvariantCulture);
                return false;
            }

            ushort formatVersion = ReadUInt16(bytes, ref offset);
            if (formatVersion != CurrentFormatVersion)
            {
                error = "format version " + formatVersion + ", this build writes " + CurrentFormatVersion +
                        " — the file on disk is from a different build";
                return false;
            }

            ushort protocolVersion = ReadUInt16(bytes, ref offset);
            uint count = ReadUInt32(bytes, ref offset);
            if (count == 0 || count > MaxEntries)
            {
                error = "entry count " + count + " is outside 1.." + MaxEntries;
                return false;
            }

            ulong exactStateHash = ReadUInt64(bytes, ref offset);
            ulong declaredPayloadHash = ReadUInt64(bytes, ref offset);
            int payloadRegionStart = offset;

            var entries = new DivergenceState0Entry[count];
            uint previousId = 0;
            for (int i = 0; i < count; i++)
            {
                if (offset + EntryHeaderBytes > bytes.Length)
                {
                    error = "entry " + i + " header runs past the end of the blob";
                    return false;
                }
                uint componentType = ReadUInt32(bytes, ref offset);
                ushort schemaVersion = ReadUInt16(bytes, ref offset);
                uint length = ReadUInt32(bytes, ref offset);

                if (i > 0 && componentType <= previousId)
                {
                    error = "component ids are not strictly ascending at entry " + i +
                            " (" + previousId + " then " + componentType + ")";
                    return false;
                }
                previousId = componentType;

                if (length > (uint)(bytes.Length - offset))
                {
                    error = "entry " + i + " claims " + length + " payload bytes, " +
                            (bytes.Length - offset) + " remain";
                    return false;
                }

                var payload = new byte[length];
                Buffer.BlockCopy(bytes, offset, payload, 0, (int)length);
                offset += (int)length;
                entries[i] = new DivergenceState0Entry(new ComponentTypeId(componentType), schemaVersion, payload);
            }

            if (offset != bytes.Length)
            {
                error = "blob has " + (bytes.Length - offset) + " trailing bytes after " + count + " entries";
                return false;
            }

            ulong actualPayloadHash = Fnv1a(bytes, payloadRegionStart, offset - payloadRegionStart);
            if (actualPayloadHash != declaredPayloadHash)
            {
                error = "payload hash 0x" + actualPayloadHash.ToString("x16", CultureInfo.InvariantCulture) +
                        " does not match the declared 0x" +
                        declaredPayloadHash.ToString("x16", CultureInfo.InvariantCulture);
                return false;
            }

            state = new DivergenceState0(formatVersion, protocolVersion, exactStateHash, entries);
            error = null;
            return true;
        }

        /// <summary>
        /// Checks a decoded blob against the local registry's identity. A blob that decodes
        /// but describes a different adapter set must be refused, not restored.
        /// </summary>
        public static bool Matches(
            in DivergenceState0 state,
            ComponentTypeId[] componentTypes,
            ushort[] schemaVersions,
            out string error)
        {
            if (componentTypes == null || schemaVersions == null)
            {
                error = "no local component identity to compare against";
                return false;
            }
            if (state.Entries.Length != componentTypes.Length)
            {
                error = "blob holds " + state.Entries.Length + " components, this process sealed " +
                        componentTypes.Length;
                return false;
            }
            for (int i = 0; i < componentTypes.Length; i++)
            {
                if (state.Entries[i].ComponentType.Value != componentTypes[i].Value)
                {
                    error = "component " + i + " is " + state.Entries[i].ComponentType.Value +
                            " in the blob and " + componentTypes[i].Value + " here";
                    return false;
                }
                if (state.Entries[i].SchemaVersion != schemaVersions[i])
                {
                    error = "component " + componentTypes[i].Value + " is schema v" +
                            state.Entries[i].SchemaVersion + " in the blob and v" + schemaVersions[i] + " here";
                    return false;
                }
            }
            error = null;
            return true;
        }

        /// <summary>The payloads in schedule order, ready for <c>RestoreAll</c>.</summary>
        public static byte[][] Payloads(in DivergenceState0 state)
        {
            var payloads = new byte[state.Entries.Length][];
            for (int i = 0; i < state.Entries.Length; i++)
                payloads[i] = state.Entries[i].Payload;
            return payloads;
        }

        // ── little-endian primitives, written by hand ──────────────────────────────
        // BitConverter is endian-dependent on paper; this file is read by a python
        // analyzer's fixtures too, so the byte order is stated rather than inherited.

        static void WriteUInt16(byte[] b, ref int o, ushort v)
        {
            b[o++] = (byte)v; b[o++] = (byte)(v >> 8);
        }

        static void WriteUInt32(byte[] b, ref int o, uint v)
        {
            b[o++] = (byte)v; b[o++] = (byte)(v >> 8); b[o++] = (byte)(v >> 16); b[o++] = (byte)(v >> 24);
        }

        static void WriteUInt64(byte[] b, ref int o, ulong v)
        {
            for (int i = 0; i < 8; i++) b[o++] = (byte)(v >> (i * 8));
        }

        static ushort ReadUInt16(byte[] b, ref int o)
        {
            ushort v = (ushort)(b[o] | (b[o + 1] << 8)); o += 2; return v;
        }

        static uint ReadUInt32(byte[] b, ref int o)
        {
            uint v = (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | ((uint)b[o + 3] << 24));
            o += 4; return v;
        }

        static ulong ReadUInt64(byte[] b, ref int o)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v |= (ulong)b[o + i] << (i * 8);
            o += 8; return v;
        }

        /// <summary>FNV-1a, the same construction StateHashBuilder uses. Integrity, not security.</summary>
        static ulong Fnv1a(byte[] bytes, int start, int length)
        {
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < length; i++)
            {
                hash ^= bytes[start + i];
                hash *= 1099511628211UL;
            }
            return hash;
        }
    }

    /// <summary>
    /// Writes and waits for <c>state0.bin</c> — the IO half, which knows nothing about state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A PARTIAL READ IS INDISTINGUISHABLE FROM DIVERGENCE. A reader polling a path the
    /// writer is still filling gets a prefix, <c>RestoreAll</c> gets nonsense, and the
    /// harness reports a first-differing tick of 0 — a setup error wearing the costume of the
    /// result. So the write goes to a sibling temp path and is then renamed, which is atomic
    /// on POSIX within one filesystem: the reader sees no file or the whole file. The payload
    /// hash inside the blob is the second line of defence.
    /// </para>
    /// <para>
    /// WAITING FOREVER IS A HUNG JOB WITH NO DIAGNOSIS. Every wait is bounded and the timeout
    /// message says which side never arrived.
    /// </para>
    /// </remarks>
    public static class DivergenceState0File
    {
        const int PollMilliseconds = 20;

        /// <summary>Writes the blob atomically. Refuses a pre-existing destination.</summary>
        public static void Write(string path, byte[] blob)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path is empty", nameof(path));
            if (blob == null) throw new ArgumentNullException(nameof(blob));

            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            if (File.Exists(full))
                throw new IOException(
                    "state0 destination already exists: " + full +
                    ". A divergence run owns its output directory; reusing one silently compares " +
                    "this run against the last one's initial state.");

            string partial = full + ".partial";
            if (File.Exists(partial)) File.Delete(partial);

            using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(blob, 0, blob.Length);
                stream.Flush(flushToDisk: true);
            }
            File.Move(partial, full);
        }

        /// <summary>
        /// Waits for a complete blob at <paramref name="path"/>. Returns null on timeout —
        /// the caller decides whether a missing writer is fatal, and says so in its own words.
        /// </summary>
        public static byte[] WaitAndRead(string path, TimeSpan timeout)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path is empty", nameof(path));
            string full = Path.GetFullPath(path);
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(full))
                {
                    try
                    {
                        return File.ReadAllBytes(full);
                    }
                    catch (IOException)
                    {
                        // The rename is atomic, but a reader can still lose a race with an
                        // antivirus scanner or a slow network mount. Retry rather than
                        // reporting a determinism failure.
                    }
                }
                Thread.Sleep(PollMilliseconds);
            }
            return null;
        }

        /// <summary>SHA-256 of the blob, hex. Both processes record it so the analyzer can prove they started equal.</summary>
        public static string Sha256Hex(byte[] blob)
        {
            if (blob == null) throw new ArgumentNullException(nameof(blob));
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(blob);
                var text = new System.Text.StringBuilder(digest.Length * 2);
                for (int i = 0; i < digest.Length; i++)
                    text.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
                return text.ToString();
            }
        }
    }
}
