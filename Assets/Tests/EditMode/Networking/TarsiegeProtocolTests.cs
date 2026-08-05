using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class TarsiegeProtocolTests
    {
        [Test]
        public void CompatibilityVersions_ArePositiveAndPinned()
        {
            // 4 since the ADR-0007 identity constants joined the surface (2026-08-05;
            // protocol-history.tsv row 4). Row 3 was the SimulationContentKind widening,
            // row 2 the C2+C3+C4 freeze.
            // Each move is an adversarially-approved bump this pin makes conscious.
            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(4));
            Assert.That(TarsiegeProtocol.TraceSchemaVersion, Is.EqualTo(1));
        }
    }
}
