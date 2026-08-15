using System;
using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class D7BaselineTruthTests
    {
        [Test]
        public void OwnershipSourceImplementsThePostV11TruthSeam()
        {
            Assert.That(
                Array.Exists(
                    typeof(NetworkPlayerOwnership).GetInterfaces(),
                    value => value.Name == "ILateJoinBaselineSource"),
                Is.True);
        }

        [Test]
        public void DefaultZeroNeverMasqueradesAsATickZeroAcknowledgement()
        {
            Assert.That(
                NetworkPlayerOwnership.IsCurrentBaselineAcknowledgement(
                    fullBaselineWasSent: true,
                    acknowledgementWasReceived: false,
                    baselineTick: 0U,
                    acknowledgedBaselineTick: 0U),
                Is.False);
        }

        [TestCase(false, true, 91U, 91U)]
        [TestCase(true, false, 91U, 91U)]
        [TestCase(true, true, 91U, 90U)]
        public void EveryMissingBaselineFactFailsClosed(
            bool sent,
            bool acknowledged,
            uint baselineTick,
            uint acknowledgedTick)
        {
            Assert.That(
                NetworkPlayerOwnership.IsCurrentBaselineAcknowledgement(
                    sent, acknowledged, baselineTick, acknowledgedTick),
                Is.False);
        }

        [Test]
        public void SentAndAcknowledgedCurrentBaselineIsComplete()
        {
            Assert.That(
                NetworkPlayerOwnership.IsCurrentBaselineAcknowledgement(
                    fullBaselineWasSent: true,
                    acknowledgementWasReceived: true,
                    baselineTick: 0U,
                    acknowledgedBaselineTick: 0U),
                Is.True);
            Assert.That(
                NetworkPlayerOwnership.IsCurrentBaselineAcknowledgement(
                    fullBaselineWasSent: true,
                    acknowledgementWasReceived: true,
                    baselineTick: uint.MaxValue,
                    acknowledgedBaselineTick: uint.MaxValue),
                Is.True);
        }
    }
}
