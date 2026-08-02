using System;
using System.Globalization;
using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// Covers <see cref="NdjsonTrace"/>. A trace is only worth writing if it can be parsed
    /// and diffed, so these tests pin the exact bytes: property order, no stray newline,
    /// invariant numbers whatever the tester's locale, and escaping strong enough that a
    /// gameplay string cannot forge a second record.
    /// </summary>
    [TestFixture]
    public sealed class NdjsonTraceTests
    {
        // ---- shape ---------------------------------------------------------------------

        [Test]
        public void Line_WritesTimeThenEventThenFieldsInOrder()
        {
            string line = NdjsonTrace.Line(12.5, "spawn", ("id", 7), ("team", "red"), ("bot", true));

            Assert.That(line, Is.EqualTo("{\"t\":12.5,\"ev\":\"spawn\",\"id\":7,\"team\":\"red\",\"bot\":true}"));
        }

        [Test]
        public void Line_PreservesTheSuppliedFieldOrderEvenWhenItLooksWrong()
        {
            string first = NdjsonTrace.Line(0, "ev", ("b", 1), ("a", 2));
            string second = NdjsonTrace.Line(0, "ev", ("a", 2), ("b", 1));

            Assert.That(first, Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"b\":1,\"a\":2}"));
            Assert.That(second, Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"a\":2,\"b\":1}"));
        }

        [Test]
        public void Line_WithNoFields_IsStillAWellFormedRecord()
        {
            Assert.That(NdjsonTrace.Line(0.25, "tick"), Is.EqualTo("{\"t\":0.25,\"ev\":\"tick\"}"));
        }

        [Test]
        public void Line_WithNullFieldsArray_IsTreatedAsNoFields()
        {
            Assert.That(NdjsonTrace.Line(0.25, "tick", null), Is.EqualTo("{\"t\":0.25,\"ev\":\"tick\"}"));
        }

        [Test]
        public void Line_HasNoTrailingNewline()
        {
            string line = NdjsonTrace.Line(1, "connect", ("addr", "127.0.0.1"));

            Assert.That(line, Does.Not.Contain("\n"));
            Assert.That(line, Does.Not.Contain("\r"));
            Assert.That(line, Does.EndWith("}"));
            Assert.That(line, Does.StartWith("{"));
        }

        [Test]
        public void Line_IsDeterministicAcrossCalls()
        {
            string first = NdjsonTrace.Line(3.5, "hit", ("dmg", 42), ("crit", false), ("by", "player-1"));
            string second = NdjsonTrace.Line(3.5, "hit", ("dmg", 42), ("crit", false), ("by", "player-1"));

            Assert.That(second, Is.EqualTo(first));
        }

        // ---- value types ----------------------------------------------------------------

        [Test]
        public void Line_NullValue_IsWrittenAsJsonNull()
        {
            Assert.That(NdjsonTrace.Line(0, "ev", ("who", null)), Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"who\":null}"));
        }

        [Test]
        public void Line_Booleans_UseJsonSpellingNotDotNetSpelling()
        {
            string line = NdjsonTrace.Line(0, "ev", ("yes", true), ("no", false));

            Assert.That(line, Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"yes\":true,\"no\":false}"));
            Assert.That(line, Does.Not.Contain("True"));
        }

        [Test]
        public void Line_AllIntegerPrimitives_AreWrittenAsNumbers()
        {
            string line = NdjsonTrace.Line(
                0, "n",
                ("sb", (sbyte)-1),
                ("b", (byte)2),
                ("s", (short)-3),
                ("us", (ushort)4),
                ("i", -5),
                ("ui", 6u),
                ("l", -7L),
                ("ul", 8UL));

            Assert.That(line, Is.EqualTo(
                "{\"t\":0,\"ev\":\"n\",\"sb\":-1,\"b\":2,\"s\":-3,\"us\":4,\"i\":-5,\"ui\":6,\"l\":-7,\"ul\":8}"));
        }

        [Test]
        public void Line_IntegerExtremes_SurviveWithoutPrecisionLoss()
        {
            string line = NdjsonTrace.Line(0, "n", ("min", long.MinValue), ("max", ulong.MaxValue));

            Assert.That(line, Is.EqualTo(
                "{\"t\":0,\"ev\":\"n\",\"min\":-9223372036854775808,\"max\":18446744073709551615}"));
        }

        [Test]
        public void Line_FloatingPointAndDecimal_AreWrittenAsNumbers()
        {
            string line = NdjsonTrace.Line(0, "n", ("f", 2.5f), ("d", 0.25), ("m", 1.5m));

            Assert.That(line, Is.EqualTo("{\"t\":0,\"ev\":\"n\",\"f\":2.5,\"d\":0.25,\"m\":1.5}"));
        }

        [Test]
        public void Line_Char_IsWrittenAsAStringNotACodePoint()
        {
            Assert.That(NdjsonTrace.Line(0, "ev", ("k", 'x')), Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"k\":\"x\"}"));
        }

        // ---- culture --------------------------------------------------------------------

        [Test]
        public void Line_UnderGermanCulture_StillUsesADotDecimalSeparator()
        {
            RunInCulture("de-DE", () =>
            {
                // Guard rather than assert: a runtime in globalization-invariant mode resolves
                // de-DE but formats like the invariant culture, and that is not a failure here.
                Assume.That(1.5.ToString(CultureInfo.CurrentCulture), Is.EqualTo("1,5"),
                    "This runtime does not apply de-DE number formatting.");

                string line = NdjsonTrace.Line(1.5, "tick", ("f", 2.5f), ("d", 0.25), ("m", 1.5m));

                Assert.That(line, Is.EqualTo("{\"t\":1.5,\"ev\":\"tick\",\"f\":2.5,\"d\":0.25,\"m\":1.5}"));
                Assert.That(line, Does.Not.Contain("\"t\":1,5"),
                    "A comma decimal separator would split the timestamp from the record.");
            });
        }

        // ---- escaping -------------------------------------------------------------------

        [Test]
        public void Line_EscapesEveryControlCharacterJsonRequires()
        {
            const string raw = "q\"b\\s\nl\rr\tt\bb\ff\0z\u001fu";

            string line = NdjsonTrace.Line(0, "esc", ("v", raw));

            Assert.That(line, Is.EqualTo(
                "{\"t\":0,\"ev\":\"esc\",\"v\":\"" +
                "q\\\"b\\\\s\\nl\\rr\\tt\\bb\\ff\\u0000z\\u001fu" +
                "\"}"));
        }

        [Test]
        public void Line_EscapesTheWholeC0Range()
        {
            for (int i = 0; i <= 0x1F; i++)
            {
                string line = NdjsonTrace.Line(0, "ev", ("v", ((char)i).ToString()));

                Assert.That(line, Does.Not.Contain(((char)i).ToString()),
                    "U+" + i.ToString("X4", CultureInfo.InvariantCulture) + " was emitted raw.");
            }
        }

        [Test]
        public void Line_DoesNotEscapeCharactersJsonAllowsRaw()
        {
            // Only U+0000-U+001F, the quote and the backslash need escaping. DEL and
            // non-ASCII stay as they are: NDJSON is UTF-8 and escaping them would only
            // make the trace harder to read.
            string line = NdjsonTrace.Line(0, "ev", ("v", "café€/\u007F"));

            Assert.That(line, Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"v\":\"café€/\u007F\"}"));
            Assert.That(line, Does.Not.Contain("\\u"));
        }

        [Test]
        public void Line_EscapesKeysAsWellAsValues()
        {
            string line = NdjsonTrace.Line(0, "ev", ("a\"b", 1));

            Assert.That(line, Is.EqualTo("{\"t\":0,\"ev\":\"ev\",\"a\\\"b\":1}"));
        }

        [Test]
        public void Line_EscapesTheEventName()
        {
            string line = NdjsonTrace.Line(0, "we\"ird\n");

            Assert.That(line, Is.EqualTo("{\"t\":0,\"ev\":\"we\\\"ird\\n\"}"));
        }

        [Test]
        public void Line_ValueCannotForgeASecondRecord()
        {
            // The classic injection: close the string, close the object, open a new one.
            string line = NdjsonTrace.Line(0, "inj", ("v", "\"},{\"ev\":\"forged"));

            Assert.That(line, Is.EqualTo(
                "{\"t\":0,\"ev\":\"inj\",\"v\":\"" + "\\\"},{\\\"ev\\\":\\\"forged" + "\"}"));
            Assert.That(line.IndexOf('{'), Is.EqualTo(0), "The record must begin exactly once.");
            Assert.That(line.LastIndexOf('}'), Is.EqualTo(line.Length - 1), "The record must end exactly once.");
        }

        [Test]
        public void Line_NewlineInValueCannotSplitTheRecord()
        {
            string line = NdjsonTrace.Line(0, "inj", ("v", "first\n{\"t\":0,\"ev\":\"forged\"}"));

            Assert.That(line.Split('\n').Length, Is.EqualTo(1), "One record must stay on one line.");
            Assert.That(line, Does.Contain("\\n"));
        }

        // ---- rejected input --------------------------------------------------------------

        [TestCase(null)]
        [TestCase("")]
        public void Line_NullOrEmptyEventName_Throws(string eventName)
        {
            Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, eventName));
        }

        [TestCase(null)]
        [TestCase("")]
        public void Line_NullOrEmptyKey_Throws(string key)
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, "ev", (key, 1)));

            Assert.That(ex.Message, Does.Contain("fields[0]"), "The message must locate the offending field.");
        }

        [Test]
        public void Line_ReportsTheIndexOfTheOffendingKey()
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, "ev", ("a", 1), ("b", 2), ("", 3)));

            Assert.That(ex.Message, Does.Contain("fields[2]"));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Line_NonFiniteTimestamp_ThrowsNamingT(double monotonicSeconds)
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(monotonicSeconds, "ev"));

            Assert.That(ex.Message, Does.Contain("'t'"));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Line_NonFiniteDoubleField_ThrowsNamingTheKey(double value)
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, "ev", ("dt", value)));

            Assert.That(ex.Message, Does.Contain("'dt'"));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Line_NonFiniteFloatField_ThrowsNamingTheKey(double value)
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, "ev", ("dt", (float)value)));

            Assert.That(ex.Message, Does.Contain("'dt'"));
        }

        [Test]
        public void Line_UnsupportedValueTypes_ThrowNamingTheKey()
        {
            // Each of these has more than one plausible JSON spelling, so the caller has to
            // choose one in their own code rather than have this pick silently.
            AssertUnsupported(new object());
            AssertUnsupported(new DateTime(2026, 1, 1));
            AssertUnsupported(TimeSpan.Zero);
            AssertUnsupported(Guid.Empty);
            AssertUnsupported(LaunchRole.Server);
            AssertUnsupported(new[] { 1, 2, 3 });
        }

        [Test]
        public void Line_UnsupportedValue_NamesTheTypeSoTheFixIsObvious()
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, "ev", ("role", LaunchRole.Server)));

            Assert.That(ex.Message, Does.Contain("'role'"));
            Assert.That(ex.Message, Does.Contain(typeof(LaunchRole).FullName));
        }

        // ---- helpers ---------------------------------------------------------------------

        static void AssertUnsupported(object value)
        {
            var ex = Assert.Throws<ArgumentException>(() => NdjsonTrace.Line(0, "ev", ("bad", value)));

            Assert.That(ex.Message, Does.Contain("'bad'"),
                "Rejecting a value of type " + value.GetType().Name + " must name the field.");
        }

        static void RunInCulture(string name, Action body)
        {
            CultureInfo culture;
            try
            {
                culture = new CultureInfo(name);
            }
            catch (CultureNotFoundException)
            {
                Assert.Ignore("Culture '" + name + "' is not available on this runtime.");
                return;
            }

            var previousCulture = CultureInfo.CurrentCulture;
            var previousUiCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
                body();
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
                CultureInfo.CurrentUICulture = previousUiCulture;
            }
        }
    }
}
