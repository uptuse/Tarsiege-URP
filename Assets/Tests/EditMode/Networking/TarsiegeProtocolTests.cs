using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class TarsiegeProtocolTests
    {
        [Test]
        public void CompatibilityVersions_ArePositiveAndPinned()
        {
            // 5 since demo-scoped health replication put a NetworkVariable on the wire
            // (2026-08-05; protocol-history.tsv row 5 — the first bump whose goldens
            // actually move). Row 4 was the ADR-0007 identity constants, row 3 the
            // SimulationContentKind widening, row 2 the C2+C3+C4 freeze.
            // Each move is an adversarially-approved bump this pin makes conscious.
            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(6));
            Assert.That(TarsiegeProtocol.TraceSchemaVersion, Is.EqualTo(1));
        }
    }
}
