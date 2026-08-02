using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class TarsiegeProtocolTests
    {
        [Test]
        public void CompatibilityVersions_ArePositiveAndPinned()
        {
            // 2 since the C2+C3+C4 freeze (2026-08-02): protocol-history.tsv row 2,
            // fingerprint 0f0d3f1204c9fd4e — the adversarially-approved bump this pin
            // exists to make conscious.
            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(2));
            Assert.That(TarsiegeProtocol.TraceSchemaVersion, Is.EqualTo(1));
        }
    }
}
