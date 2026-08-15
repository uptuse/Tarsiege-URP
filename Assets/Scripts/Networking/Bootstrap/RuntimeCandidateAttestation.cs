using System;
using System.Diagnostics;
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
            using (Process process = Process.GetCurrentProcess())
            {
                ProcessModule module = process.MainModule;
                string path = module != null ? module.FileName : null;
                return Capture(manifest, payload, role, buildGuid, path);
            }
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
