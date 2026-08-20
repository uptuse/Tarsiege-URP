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
        public void PaletteAvoidsCombatRedForPersistentMeters()
        {
            Assert.That(Hud2026Layout.Mint.g, Is.GreaterThan(Hud2026Layout.Mint.r));
            Assert.That(Hud2026Layout.Cyan.b, Is.GreaterThan(Hud2026Layout.Cyan.r));
            Assert.That(Hud2026Layout.Amber.g, Is.GreaterThan(Hud2026Layout.Amber.b));
        }
    }
}
