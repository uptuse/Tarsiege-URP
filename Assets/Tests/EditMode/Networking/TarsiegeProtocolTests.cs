using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class TarsiegeProtocolTests
    {
        [Test]
        public void CompatibilityVersions_ArePositiveAndPinned()
        {
            // 3 since the SimulationContentKind widening (2026-08-02, catalog #112
            // kind-migrate; protocol-history.tsv row 3). Row 2 was the C2+C3+C4 freeze.
            // Each move is an adversarially-approved bump this pin makes conscious.
            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(3));
            Assert.That(TarsiegeProtocol.TraceSchemaVersion, Is.EqualTo(1));
        }
    }
}
