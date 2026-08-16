using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class TarsiegeProtocolTests
    {
        [Test]
        public void CompatibilityVersions_ArePositiveAndPinned()
        {
            // 8 since D-1 put the wire command on the surface (2026-08-06; protocol-history
            // row 8): PlayerCommand's 14-byte headerless layout, PlayerCommandPacket's
            // 61-byte headered packet, CommandButton, and SubmitInputRpc's signature going
            // from ten scalars to one struct. UNLIKE v7 THIS BUMP MOVES THE GOLDENS, and by
            // two mechanisms at once — two state-struct rows are APPENDED and the
            // SubmitInputRpc ProtocolMessageSchema row is REPLACED IN PLACE, the first
            // CHANGED-member bump this project has done.
            // Row 7 was D-0's SimDiagnosticCode registry (goldens byte-identical), row 6 the
            // C5 bundle freeze, row 5 demo-scoped health replication, row 4 the ADR-0007
            // identity constants, row 3 the SimulationContentKind widening, row 2 the
            // C2+C3+C4 freeze. Each move is an adversarially-approved bump this pin makes
            // conscious.
            Assert.That(TarsiegeProtocol.Version, Is.EqualTo(13));
            Assert.That(TarsiegeProtocol.TraceSchemaVersion, Is.EqualTo(1));
        }
    }
}
