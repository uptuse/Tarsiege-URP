using System;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class RuntimeCandidateAttestationTests
    {
        string _executable;

        [SetUp]
        public void SetUp()
        {
            _executable = Path.Combine(
                Path.GetTempPath(),
                "tarsiege-candidate-" + Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(_executable, new byte[] { 1, 3, 3, 7 });
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_executable)) File.Delete(_executable);
        }

        [Test]
        public void FrozenManifestPayloadBuildAndExecutableProduceOneClosedIdentity()
        {
            SimulationContentManifest manifest = CanonicalManifestSource.Build();
            byte[] payload = ConnectionApprovalGate.BuildLocalPayload(manifest.Hash);

            RuntimeCandidateIdentity identity = RuntimeCandidateAttestation.Capture(
                manifest,
                payload,
                LaunchRole.Server,
                "0123456789abcdef0123456789abcdef",
                _executable);

            Assert.That(identity.Role, Is.EqualTo("server"));
            Assert.That(identity.FamilyId,
                Is.EqualTo("v12-" + manifest.Hash));
            Assert.That(identity.BuildGuid,
                Is.EqualTo("0123456789abcdef0123456789abcdef"));
            Assert.That(identity.ProtocolVersion, Is.EqualTo(12));
            Assert.That(identity.ManifestFormatVersion, Is.EqualTo(manifest.FormatVersion));
            Assert.That(identity.ManifestEntryCount, Is.EqualTo(manifest.Entries.Count));
            Assert.That(identity.ContentHash, Is.EqualTo(manifest.Hash.ToString()));
            Assert.That(identity.PayloadHex,
                Is.EqualTo(BytesToHex(payload)));
            Assert.That(identity.ExecutableSha256,
                Is.EqualTo("acb86a9cb70a84f695de89e7fe22819466205759d798d52d4a3dd95b0cdaa2a1"));
        }

        [Test]
        public void PayloadManifestAndArtifactInputsFailClosed()
        {
            SimulationContentManifest manifest = CanonicalManifestSource.Build();
            byte[] payload = ConnectionApprovalGate.BuildLocalPayload(manifest.Hash);
            payload[2] ^= 1;

            Assert.Throws<InvalidOperationException>(() =>
                RuntimeCandidateAttestation.Capture(
                    manifest, payload, LaunchRole.Client, "build-guid", _executable));
            Assert.Throws<InvalidOperationException>(() =>
                RuntimeCandidateAttestation.Capture(
                    manifest,
                    ConnectionApprovalGate.BuildLocalPayload(manifest.Hash),
                    LaunchRole.Client,
                    "",
                    _executable));
            Assert.Throws<InvalidOperationException>(() =>
                RuntimeCandidateAttestation.Capture(
                    manifest,
                    ConnectionApprovalGate.BuildLocalPayload(manifest.Hash),
                    LaunchRole.Client,
                    "build-guid",
                    "relative-client"));
        }

        [Test]
        public void LaunchExecutableResolvesWithoutTheMonoModuleTable()
        {
            // Process.MainModule kills both Linux players before their first trace line:
            // the stripped server aborts on the w32process.c:48 assertion and the client
            // faults in the same icall. The resolver must answer from argv[0], the
            // "<executable>_Data" sibling, or /proc/self/exe instead.
            string resolved = RuntimeCandidateAttestation.ResolveLaunchExecutable();

            Assert.That(resolved, Is.Not.Null.And.Not.Empty);
            Assert.That(Path.IsPathRooted(resolved), Is.True,
                "attestation requires an absolute launch executable");
            Assert.That(File.Exists(resolved), Is.True,
                "resolved launch executable must exist so it can be hashed");

            // The prose above names the trap deliberately, so only executable lines count.
            string[] lines = File.ReadAllLines(Path.Combine(
                Path.GetDirectoryName(Application.dataPath),
                "Assets/Scripts/Networking/Bootstrap/RuntimeCandidateAttestation.cs"));
            foreach (string line in lines)
            {
                string code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                Assert.That(code, Does.Not.Contain("MainModule"),
                    "the Mono module table must not return to this attestation path");
                Assert.That(code, Does.Not.Contain("using System.Diagnostics"),
                    "attestation must not depend on the System.Diagnostics process API");
            }
        }

        [Test]
        public void RuntimeSitesAndClientBuildReportContractArePresent()
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            string controller = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs"));
            string player = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));
            string recorder = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs"));
            string builder = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Editor/Build/PlayerBuilder.cs"));
            string registry = File.ReadAllText(Path.Combine(
                root, "Tools/boundary/a2/trace-events.tsv"));

            StringAssert.Contains("RecordCandidateBind", recorder);
            StringAssert.Contains("connection_approval_accepted", controller);
            StringAssert.Contains("player_spawned", controller);
            StringAssert.Contains("baseline_full_sent", player);
            StringAssert.Contains("tarsiege.client-build-report.v1", builder);
            StringAssert.Contains("FinalizeLatestLinuxClientBuildFromMcp", builder);
            StringAssert.Contains("Builds/Logs/linux-client-buildreport.tsv", builder);
            foreach (string eventName in new[]
                     {
                         "candidate_bind\t1\t",
                         "connection_approval_accepted\t1\t",
                         "baseline_full_sent\t1\t",
                         "player_spawned\t1\t"
                     })
                StringAssert.Contains(eventName, registry);
        }

        static string BytesToHex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
    }
}
