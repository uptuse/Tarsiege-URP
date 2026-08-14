using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    public sealed class D3bReceiptAuthorityWiringTests
    {
        static string Source()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return File.ReadAllText(Path.Combine(root,
                "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));
        }

        static string Method(string source, string signature, string nextSignature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), signature);
            int end = source.IndexOf(nextSignature, start + signature.Length,
                StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), nextSignature);
            return source.Substring(start, end - start);
        }

        [Test]
        public void ActiveStampArmUsesOnePairedCallWithFrozenHeadroomAndNoRtt()
        {
            string source = Source();
            string method = Method(source, "uint NextCommandTick()", "// Row 11 mint-sample stash");
            int project = method.IndexOf("_authorityProjector.TryProject", StringComparison.Ordinal);
            int advance = method.IndexOf("_tickEstimator.AdvanceOneTick()", StringComparison.Ordinal);
            int estimate = method.IndexOf("unchecked(authorityFed + AuthorityHeadroomTicks), 0d",
                StringComparison.Ordinal);

            Assert.That(source.Contains("const uint AuthorityHeadroomTicks = 6u"), Is.True);
            Assert.That(project, Is.GreaterThan(0));
            Assert.That(advance, Is.GreaterThan(project));
            Assert.That(estimate, Is.GreaterThan(advance));
            Assert.That(method.IndexOf("_tickEstimator.AdvanceOneTick()", advance + 1,
                StringComparison.Ordinal), Is.EqualTo(-1));
            Assert.That(method.Contains("EstimateSendTick(observed, rtt)"), Is.True,
                "pre-anchor row-11 standing arm must remain");
        }

[Test]
        public void CorrectionStagesOnlyDecodedSequenceAndNeverUsesAuthoritativeTickOrResendHistory()
        {
            string source = Source();
            string rpc = Method(source, "void OwnerCorrectionRpc(", "void ReportOwnerPrediction(");
            int refusal = rpc.IndexOf("message.DecodeCode != SimDiagnosticCode.None",
                StringComparison.Ordinal);
            int stage = rpc.IndexOf("_authorityProjector.TryStageCorrection",
                StringComparison.Ordinal);
            Assert.That(refusal, Is.GreaterThanOrEqualTo(0));
            Assert.That(stage, Is.GreaterThan(refusal));
            Assert.That(rpc.IndexOf("message.Correction.LastAcceptedSequence", stage,
                StringComparison.Ordinal), Is.GreaterThan(stage));
            Assert.That(rpc.Contains("TryStageCorrection(message.Correction.AuthoritativeTick"),
                Is.False);
            Assert.That(rpc.Contains("_sendHistory"), Is.False,
                "correction anchor resolution must never consult the four-command resend ring");
        }

        [Test]
        public void SentStampIsRecordedAfterSequenceConstructionAndOutsideResendHistory()
        {
            string source = Source();
            string send = Method(source, "void SendOneCommand()", "uint NextCommandTick()");
            int sequence = send.IndexOf("ushort sequence =", StringComparison.Ordinal);
            int record = send.IndexOf("_authorityProjector.RecordSent(sequence, _commandTick)",
                StringComparison.Ordinal);
            int resend = send.IndexOf("PushSendHistory(command)", StringComparison.Ordinal);
            Assert.That(record, Is.GreaterThan(sequence));
            Assert.That(record, Is.LessThan(resend));
            Assert.That(send.Contains("_sendHistory.TryStageCorrection"), Is.False);
        }

        [Test]
        public void SpawnAndDespawnResetProjectorAndEstimator()
        {
            string source = Source();
            string spawn = Method(source, "public override void OnNetworkSpawn()",
                "void OnClientNetworkTick()");
            string despawn = Method(source, "public override void OnNetworkDespawn()",
                "void SetOwnerPresentation(");
            foreach (string method in new[] { spawn, despawn })
            {
                Assert.That(method.Contains("_authorityProjector.Reset()"), Is.True);
                Assert.That(method.Contains("_tickEstimator = null"), Is.True);
            }
        }
    }
}
