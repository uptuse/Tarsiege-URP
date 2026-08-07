using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class TarsiegeProtocolTests
    {
        [Test]
        public void CompatibilityVersions_ArePositiveAndPinned()
        {
            // 7 since D-0 put the SimDiagnosticCode registry into the surface (2026-08-06;
            // protocol-history.tsv row 7 — enum membership has NO golden representation, so
            // the goldens are byte-identical across this bump, exactly as at rows 3 and 4).
            // Row 6 was the C5 bundle freeze, row 5 demo-scoped health replication, row 4 the
            // ADR-0007 identity constants, row 3 the SimulationContentKind widening, row 2
            // the C2+C3+C4 freeze. Each move is an adversarially-approved bump this pin makes
            // conscious.
            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(7));
            Assert.That(TarsiegeProtocol.TraceSchemaVersion, Is.EqualTo(1));
        }
    }
}
