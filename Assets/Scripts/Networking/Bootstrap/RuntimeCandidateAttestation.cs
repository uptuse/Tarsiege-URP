using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    internal readonly struct RuntimeCandidateIdentity
    {
        internal readonly string Role;
        internal readonly string FamilyId;
        internal readonly string BuildGuid;
        internal readonly ushort ProtocolVersion;
        internal readonly ushort ManifestFormatVersion;
        internal readonly int ManifestEntryCount;
        internal readonly string ContentHash;
        internal readonly string PayloadHex;
        internal readonly string ExecutableSha256;

        internal RuntimeCandidateIdentity(
            string role,
            string familyId,
            string buildGuid,
            ushort protocolVersion,
            ushort manifestFormatVersion,
            int manifestEntryCount,
            string contentHash,
            string payloadHex,
            string executableSha256)
        {
            Role = role;
            FamilyId = familyId;
            BuildGuid = buildGuid;
            ProtocolVersion = protocolVersion;
            ManifestFormatVersion = manifestFormatVersion;
            ManifestEntryCount = manifestEntryCount;
            ContentHash = contentHash;
            PayloadHex = payloadHex;
            ExecutableSha256 = executableSha256;
        }
    }

    /// <summary>
    /// Derives one process identity from the controller-owned frozen content snapshot,
    /// its exact NGO approval payload, Unity's target-specific BuildReport GUID, and the
    /// launch executable bytes. The family ID is intentionally content-derived because
    /// separately built server and client targets have different build GUIDs.
    /// </summary>
    internal static class RuntimeCandidateAttestation
    {
        internal static RuntimeCandidateIdentity Capture(
            SimulationContentManifest manifest,
            byte[] payload,
            LaunchRole role,
            string buildGuid,
            string executablePath)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (payload == null || payload.Length != ConnectionApprovalGate.PayloadBytes)
                throw new InvalidOperationException(
                    "Runtime candidate attestation requires the exact 34-byte approval payload.");
            byte[] expected = ConnectionApprovalGate.BuildLocalPayload(manifest.Hash);
            if (!BytesEqual(payload, expected))
                throw new InvalidOperationException(
                    "Runtime candidate attestation payload disagrees with the frozen manifest.");
            if (string.IsNullOrWhiteSpace(buildGuid))
                throw new InvalidOperationException(
                    "Runtime candidate attestation requires Application.buildGUID.");
            if (string.IsNullOrWhiteSpace(executablePath) || !Path.IsPathRooted(executablePath) ||
                !File.Exists(executablePath))
                throw new InvalidOperationException(
                    "Runtime candidate attestation requires an absolute launch executable.");

            string contentHash = manifest.Hash.ToString();
            return new RuntimeCandidateIdentity(
                role.ToString().ToLowerInvariant(),
                "v" + SimulationProtocol.Version + "-" + contentHash,
                buildGuid,
                SimulationProtocol.Version,
                manifest.FormatVersion,
                manifest.Entries.Count,
                contentHash,
                LowerHex(payload),
                Sha256(executablePath));
        }

        internal static RuntimeCandidateIdentity CaptureCurrentProcess(
            SimulationContentManifest manifest,
            byte[] payload,
            LaunchRole role,
            string buildGuid)
        {
            return Capture(
                manifest, payload, role, buildGuid, ResolveLaunchExecutable());
        }

        /// <summary>
        /// Resolves the launch executable without <c>Process.MainModule</c>. Mono's module
        /// table is unusable inside a Linux player: the dedicated server aborts on the
        /// <c>w32process.c:48</c> assertion — managed stripping removes the fields that
        /// <c>GetModules_icall</c> binds to — and the standalone client faults in the same
        /// call. Both deaths land before the first trace line, so the portable-looking API
        /// is the one path this attestation cannot take. Every fallback here answers the
        /// same question the module table did: which file did the kernel actually launch.
        /// </summary>
        internal static string ResolveLaunchExecutable()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            string launched = arguments != null && arguments.Length > 0 ? arguments[0] : null;
            if (IsExistingFile(launched)) return Path.GetFullPath(launched);

            // Unity always writes the payload directory as "<executable>_Data" beside
            // the launcher, so the sibling is authoritative when argv[0] was rewritten.
            const string dataSuffix = "_Data";
            string data = UnityEngine.Application.dataPath;
            if (!string.IsNullOrEmpty(data) && data.EndsWith(dataSuffix, StringComparison.Ordinal))
            {
                string sibling = data.Substring(0, data.Length - dataSuffix.Length);
                if (IsExistingFile(sibling)) return Path.GetFullPath(sibling);
            }

            const string procSelfExe = "/proc/self/exe";
            if (IsExistingFile(procSelfExe)) return procSelfExe;

            throw new InvalidOperationException(
                "Runtime candidate attestation could not resolve the launch executable.");
        }

        static bool IsExistingFile(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }

        static bool BytesEqual(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            int difference = 0;
            for (int i = 0; i < left.Length; i++) difference |= left[i] ^ right[i];
            return difference == 0;
        }

        static string Sha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                return LowerHex(sha.ComputeHash(stream));
        }

        static string LowerHex(byte[] bytes)
        {
            var text = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) text.Append(bytes[i].ToString("x2"));
            return text.ToString();
        }
    }
}
