using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.EditMode.Simulation
{
    public sealed class D3bCorrectionAuthorityProjectorTests
    {
        [Test]
        public void ACorrectionResolvesBeyondTheFourCommandResendRing()
        {
            var projector = new CorrectionAuthorityProjector();
            for (ushort sequence = 1; sequence <= 12; sequence++)
                projector.RecordSent(sequence, (uint)(1000 + sequence));

            Assert.That(projector.TryStageCorrection(3), Is.True);
            Assert.That(projector.TryProject(out uint raw, out uint fed), Is.True);
            Assert.That(raw, Is.EqualTo(1003u));
            Assert.That(fed, Is.EqualTo(1003u));
        }

        [Test]
        public void TheExistingCommandHistoryContractBoundsAndEvictsTheRing()
        {
            var projector = new CorrectionAuthorityProjector();
            Assert.That(projector.Capacity, Is.EqualTo(SimulationProtocol.CommandHistoryTicks));

            for (int index = 0; index <= projector.Capacity; index++)
                projector.RecordSent((ushort)(index + 1), (uint)(2000 + index));

            Assert.That(projector.Count, Is.EqualTo(projector.Capacity));
            Assert.That(projector.TryStageCorrection(1), Is.False);
            Assert.That(projector.TryStageCorrection((ushort)(projector.Capacity + 1)), Is.True);
        }

        [Test]
        public void SequenceWrapResolvesTheNewestExactGeneration()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(ushort.MaxValue, 3000u);
            projector.RecordSent(0, 3001u);
            projector.RecordSent(1, 3002u);

            Assert.That(projector.TryStageCorrection(0), Is.True);
            Assert.That(projector.TryProject(out uint raw, out _), Is.True);
            Assert.That(raw, Is.EqualTo(3001u));
        }

[Test]
        public void ConflictingOlderSequenceGenerationCannotBeatNewestExactMapping()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(42, 3100u);
            projector.RecordSent(43, 3101u);
            projector.RecordSent(42, 3200u);

            Assert.That(projector.TryStageCorrection(42), Is.True);
            Assert.That(projector.TryProject(out uint raw, out _), Is.True);
            Assert.That(raw, Is.EqualTo(3200u));
        }


        [Test]
        public void AStagedCorrectionActivatesAtTheNextMintAndReceiptAgeAdvances()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(7, 4000u);
            Assert.That(projector.TryStageCorrection(7), Is.True);

            Assert.That(projector.TryProject(out uint a, out _), Is.True);
            Assert.That(projector.TryProject(out uint b, out _), Is.True);
            Assert.That(projector.TryProject(out uint c, out _), Is.True);
            Assert.That(new[] { a, b, c }, Is.EqualTo(new uint[] { 4000, 4001, 4002 }));
        }

        [Test]
        public void ANewerStageWinsAndAnUnresolvedStageDoesNotDisturbTheLiveAnchor()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(10, 5000u);
            projector.RecordSent(11, 6000u);
            Assert.That(projector.TryStageCorrection(10), Is.True);
            Assert.That(projector.TryStageCorrection(11), Is.True);
            Assert.That(projector.TryProject(out uint first, out _), Is.True);
            Assert.That(first, Is.EqualTo(6000u));

            Assert.That(projector.TryStageCorrection(99), Is.False);
            Assert.That(projector.TryProject(out uint second, out _), Is.True);
            Assert.That(second, Is.EqualTo(6001u));
        }

        [Test]
        public void WidthTwoBoundaryFilterSmoothsOneTickPhaseAndPassesExactBoundary()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(1, 7000u);
            projector.RecordSent(2, 7004u);
            Assert.That(projector.TryStageCorrection(1), Is.True);
            Assert.That(projector.TryProject(out _, out uint seeded), Is.True);
            Assert.That(seeded, Is.EqualTo(7000u));

            // New raw 7004 against expected 7001 has deviation +3 and passes raw.
            Assert.That(projector.TryStageCorrection(2), Is.True);
            Assert.That(projector.TryProject(out uint rawStep, out uint fedStep), Is.True);
            Assert.That(rawStep, Is.EqualTo(7004u));
            Assert.That(fedStep, Is.EqualTo(7004u));

            projector.RecordSent(3, 7006u);
            Assert.That(projector.TryStageCorrection(3), Is.True);
            // Expected is 7005, raw 7006 is +1 boundary phase: smooth to expected.
            Assert.That(projector.TryProject(out uint rawJitter, out uint fedJitter), Is.True);
            Assert.That(rawJitter, Is.EqualTo(7006u));
            Assert.That(fedJitter, Is.EqualTo(7005u));

            projector.RecordSent(4, 7008u);
            Assert.That(projector.TryStageCorrection(4), Is.True);
            // Expected is 7006, raw 7008 is exact deviation +2: pass raw.
            Assert.That(projector.TryProject(out uint rawBoundary, out uint fedBoundary), Is.True);
            Assert.That(rawBoundary, Is.EqualTo(7008u));
            Assert.That(fedBoundary, Is.EqualTo(7008u));
        }

[Test]
        public void IsolatedZeroStepRawJitterAdvancesTheExpectedFeed()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(20, 7100u);
            Assert.That(projector.TryStageCorrection(20), Is.True);
            Assert.That(projector.TryProject(out uint firstRaw, out uint firstFed), Is.True);
            Assert.That(firstRaw, Is.EqualTo(7100u));
            Assert.That(firstFed, Is.EqualTo(7100u));

            projector.RecordSent(21, 7100u);
            Assert.That(projector.TryStageCorrection(21), Is.True);
            Assert.That(projector.TryProject(out uint repeatedRaw, out uint smoothedFed), Is.True);
            Assert.That(repeatedRaw, Is.EqualTo(7100u));
            Assert.That(smoothedFed, Is.EqualTo(7101u));
        }


        [Test]
        public void WrapSafeFilterAndResetAreExplicit()
        {
            var projector = new CorrectionAuthorityProjector();
            projector.RecordSent(1, uint.MaxValue);
            Assert.That(projector.TryStageCorrection(1), Is.True);
            Assert.That(projector.TryProject(out uint a, out uint fedA), Is.True);
            Assert.That(a, Is.EqualTo(uint.MaxValue));
            Assert.That(fedA, Is.EqualTo(uint.MaxValue));
            Assert.That(projector.TryProject(out uint b, out uint fedB), Is.True);
            Assert.That(b, Is.EqualTo(0u));
            Assert.That(fedB, Is.EqualTo(0u));

            projector.Reset();
            Assert.That(projector.Count, Is.Zero);
            Assert.That(projector.IsActive, Is.False);
            Assert.That(projector.TryStageCorrection(1), Is.False);
            Assert.That(projector.TryProject(out _, out _), Is.False);
        }
    }
}
