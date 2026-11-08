using NUnit.Framework;

namespace Tarsiege.Tests
{
    public sealed class Hud2026LayoutTests
    {
        [Test]
        public void CornerInstrumentsShareOneDiameterAndSafeMargin()
        {
            Assert.That(Hud2026Layout.CornerInstrumentSize, Is.EqualTo(176f));
            Assert.That(Hud2026Layout.SafeMargin, Is.EqualTo(36f));
            Assert.That(Hud2026Layout.CornerOpticalTop, Is.EqualTo(34f));
        }

        [Test]
        public void MirroredStatusRailsUseSymmetricResponsiveGeometry()
        {
            Assert.That(Hud2026Layout.SideRailWidth, Is.EqualTo(74f));
            Assert.That(Hud2026Layout.SideRailEdge, Is.EqualTo(20f));
            Assert.That(Hud2026Layout.SideRailTopPercent, Is.EqualTo(18f));
            Assert.That(Hud2026Layout.SideRailHeightPercent, Is.EqualTo(64f));

            var left = new PlayerStatusRailElement(false);
            var right = new PlayerStatusRailElement(true);
            Assert.That(left.RightSide, Is.False);
            Assert.That(right.RightSide, Is.True);
            Assert.That(left.style.width.value.value, Is.EqualTo(right.style.width.value.value));
        }

        [Test]
        public void StatusColorIsRestrainedAndSpeedRemainsProminent()
        {
            Assert.That(Hud2026Layout.SideRailActiveAlpha, Is.InRange(0.65f, 0.75f));
            Assert.That(Hud2026Layout.SpeedInstrumentWidth, Is.EqualTo(252f));
            Assert.That(Hud2026Layout.SpeedInstrumentHeight, Is.EqualTo(80f));
        }

        [Test]
        public void LowStatusWarningsFlashExactlyThreeTimesWithHysteresis()
        {
            Assert.That(Hud2026Layout.WarningFlashCount, Is.EqualTo(3));
            Assert.That(Hud2026Layout.WarningFlashDuration, Is.GreaterThan(1f));
            Assert.That(Hud2026Layout.HealthLowThreshold, Is.EqualTo(0.30f));
            Assert.That(Hud2026Layout.EnergyLowThreshold, Is.EqualTo(0.18f));
            Assert.That(Hud2026Layout.WarningRecoverMargin, Is.GreaterThan(0f));
        }

        [Test]
        public void PaletteAvoidsCombatRedForPersistentMeters()
        {
            Assert.That(Hud2026Layout.Mint.g, Is.GreaterThan(Hud2026Layout.Mint.r));
            Assert.That(Hud2026Layout.Cyan.b, Is.GreaterThan(Hud2026Layout.Cyan.r));
            Assert.That(Hud2026Layout.Amber.g, Is.GreaterThan(Hud2026Layout.Amber.b));
        }
    }
}
