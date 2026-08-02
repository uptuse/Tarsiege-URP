using System;
using System.Globalization;
using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// Covers <see cref="LaunchArgs"/>: the documented defaults, both flag syntaxes, the
    /// argv Unity actually hands a batch-mode player, and every way an operator can get a
    /// value wrong. The failure these guard against is a dedicated server that silently
    /// listens on the wrong port because one argument was mistyped.
    /// </summary>
    [TestFixture]
    public sealed class LaunchArgsTests
    {
        // ---- defaults -----------------------------------------------------------------

        [Test]
        public void Constants_MatchTheDocumentedDefaults()
        {
            Assert.That(LaunchConfig.DefaultAddress, Is.EqualTo("127.0.0.1"));
            Assert.That(LaunchConfig.DefaultPort, Is.EqualTo(7979));
            Assert.That(LaunchConfig.DefaultListenAddress, Is.EqualTo("0.0.0.0"));
            Assert.That(LaunchConfig.DefaultTracePath, Is.EqualTo(string.Empty));
            Assert.That(LaunchConfig.DefaultAutoQuitSeconds, Is.EqualTo(0));
            Assert.That(LaunchConfig.DefaultSimulatedDelayMs, Is.EqualTo(0));
            Assert.That(LaunchConfig.DefaultSimulatedJitterMs, Is.EqualTo(0));
            Assert.That(LaunchConfig.DefaultSimulatedLossPercent, Is.EqualTo(0));
            Assert.That(LaunchConfig.DefaultSimulatedLossInterval, Is.EqualTo(0));
            Assert.That(LaunchConfig.DefaultRole, Is.EqualTo(LaunchRole.None));
        }

        [Test]
        public void Parse_EmptyArgs_ReturnsDefaults()
        {
            var config = LaunchArgs.Parse(Array.Empty<string>(), out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.None));
            Assert.That(config.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(config.Port, Is.EqualTo(7979));
            Assert.That(config.ListenAddress, Is.EqualTo("0.0.0.0"));
            Assert.That(config.TracePath, Is.EqualTo(string.Empty));
            Assert.That(config.AutoQuitSeconds, Is.EqualTo(0));
            Assert.That(config.SimulatedDelayMs, Is.EqualTo(0));
            Assert.That(config.SimulatedJitterMs, Is.EqualTo(0));
            Assert.That(config.SimulatedLossPercent, Is.EqualTo(0));
            Assert.That(config.SimulatedLossInterval, Is.EqualTo(0));
            Assert.That(config.HasNetworkImpairment, Is.False);
            Assert.That(config.IsTracing, Is.False);
            Assert.That(diagnostics.Count, Is.EqualTo(0));
            Assert.That(config, Is.EqualTo(LaunchConfig.Default));
        }

        [Test]
        public void Parse_NullArgs_ReturnsDefaultsAndNeverThrows()
        {
            var config = LaunchArgs.Parse(null, out var diagnostics);

            Assert.That(config, Is.EqualTo(LaunchConfig.Default));
            Assert.That(diagnostics, Is.Not.Null);
            Assert.That(diagnostics.Count, Is.EqualTo(0));
            Assert.That(LaunchArgs.Parse(null), Is.EqualTo(LaunchConfig.Default));
        }

        [Test]
        public void Parse_NullElements_AreIgnored()
        {
            var config = LaunchArgs.Parse(new[] { null, "-role", "server", null, "-port", "8100" }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Server));
            Assert.That(config.Port, Is.EqualTo(8100));
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        [Test]
        public void Parse_NullValueToken_CountsAsMissing()
        {
            var config = LaunchArgs.Parse(new[] { "-role", null }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.None));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-role").And.Contain("missing value"));
        }

        [Test]
        public void DefaultStruct_StillReportsUsableStrings()
        {
            var config = default(LaunchConfig);

            Assert.That(config.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(config.ListenAddress, Is.EqualTo("0.0.0.0"));
            Assert.That(config.TracePath, Is.EqualTo(string.Empty));
        }

        // ---- both syntaxes ------------------------------------------------------------

        [Test]
        public void Parse_SpaceSeparatedSyntax_ReadsEveryFlag()
        {
            var config = LaunchArgs.Parse(
                new[]
                {
                    "-role", "host",
                    "-address", "10.0.0.5",
                    "-port", "7000",
                    "-listen", "192.168.1.10",
                    "-tracePath", "/tmp/session.ndjson",
                    "-autoQuitSeconds", "30",
                },
                out var diagnostics);

            AssertFullyPopulated(config);
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        [Test]
        public void Parse_EqualsSyntax_ReadsEveryFlag()
        {
            var config = LaunchArgs.Parse(
                new[]
                {
                    "-role=host",
                    "-address=10.0.0.5",
                    "-port=7000",
                    "-listen=192.168.1.10",
                    "-tracePath=/tmp/session.ndjson",
                    "-autoQuitSeconds=30",
                },
                out var diagnostics);

            AssertFullyPopulated(config);
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        [Test]
        public void Parse_BothSyntaxes_ProduceIdenticalConfigs()
        {
            var spaced = LaunchArgs.Parse(new[] { "-role", "client", "-address", "example.test", "-port", "7001" });
            var joined = LaunchArgs.Parse(new[] { "-role=client", "-address=example.test", "-port=7001" });

            Assert.That(joined, Is.EqualTo(spaced));
        }

        [Test]
        public void Parse_MixedSyntaxesInOneCommandLine_AreBothHonoured()
        {
            var config = LaunchArgs.Parse(new[] { "-role=server", "-port", "7002", "-listen=127.0.0.2" });

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Server));
            Assert.That(config.Port, Is.EqualTo(7002));
            Assert.That(config.ListenAddress, Is.EqualTo("127.0.0.2"));
        }

        [Test]
        public void Parse_DoubleDashPrefix_IsAccepted()
        {
            var config = LaunchArgs.Parse(new[] { "--role", "client", "--port=7003" }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Client));
            Assert.That(config.Port, Is.EqualTo(7003));
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        // ---- case insensitivity -------------------------------------------------------

        [Test]
        public void Parse_FlagNamesAndValues_AreCaseInsensitive()
        {
            var config = LaunchArgs.Parse(
                new[]
                {
                    "-ROLE", "SERVER",
                    "-Address", "Host.Example",
                    "-PORT", "7004",
                    "-Listen", "0.0.0.0",
                    "-TRACEPATH", "/tmp/T.ndjson",
                    "-AutoQuitSeconds", "12",
                },
                out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Server));
            Assert.That(config.Port, Is.EqualTo(7004));
            Assert.That(config.AutoQuitSeconds, Is.EqualTo(12));
            Assert.That(diagnostics.Count, Is.EqualTo(0));

            // Values that are not enum-like keep their casing: a path and a host name are
            // data, and lower-casing them would break a case-sensitive filesystem.
            Assert.That(config.Address, Is.EqualTo("Host.Example"));
            Assert.That(config.TracePath, Is.EqualTo("/tmp/T.ndjson"));
        }

        [TestCase("none", LaunchRole.None)]
        [TestCase("host", LaunchRole.Host)]
        [TestCase("client", LaunchRole.Client)]
        [TestCase("server", LaunchRole.Server)]
        [TestCase("Server", LaunchRole.Server)]
        [TestCase("SERVER", LaunchRole.Server)]
        [TestCase("HoSt", LaunchRole.Host)]
        public void Parse_RoleValue_IsCaseInsensitive(string value, LaunchRole expected)
        {
            var config = LaunchArgs.Parse(new[] { "-role", value }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(expected));
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        // ---- Unity argv noise ---------------------------------------------------------

        [Test]
        public void Parse_UnityBatchModeArgv_IgnoresEverythingItDoesNotOwn()
        {
            var argv = new[]
            {
                "/Applications/Unity/Hub/Editor/6000.0.30f1/Unity.app/Contents/MacOS/Unity",
                "-batchmode",
                "-nographics",
                "-projectPath", "/Users/build/Tarsiege-URP",
                "-executeMethod", "Tarsiege.Editor.Build.Pipeline.Run",
                "-logFile", "-",
                "-quit",
                "-role", "server",
                "-port", "8123",
            };

            var config = LaunchArgs.Parse(argv, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Server));
            Assert.That(config.Port, Is.EqualTo(8123));
            Assert.That(config.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(config.ListenAddress, Is.EqualTo("0.0.0.0"));
            Assert.That(diagnostics.Count, Is.EqualTo(0), "Unity's own flags must not be reported as our problem.");
        }

        [Test]
        public void Parse_UnknownFlagValues_DoNotLeakIntoRecognisedFlags()
        {
            // "-scene" is not ours, so neither it nor its value may be consumed.
            var config = LaunchArgs.Parse(new[] { "-scene", "TarsiegeSandbox", "-role", "host" }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Host));
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        // ---- invalid values -----------------------------------------------------------

        [TestCase("0")]
        [TestCase("99999")]
        [TestCase("abc")]
        [TestCase("")]
        [TestCase("-1")]
        [TestCase("65536")]
        [TestCase("7000.5")]
        [TestCase("99999999999999999999")]
        public void Parse_InvalidPort_FallsBackToDefaultWithOneDiagnostic(string value)
        {
            var config = LaunchArgs.Parse(new[] { "-port", value }, out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(7979));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-port").And.Contain("'" + value + "'"));
        }

        [TestCase("1")]
        [TestCase("7979")]
        [TestCase("65535")]
        public void Parse_PortBoundaries_AreAccepted(string value)
        {
            var config = LaunchArgs.Parse(new[] { "-port", value }, out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(ushort.Parse(value, CultureInfo.InvariantCulture)));
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        [Test]
        public void Parse_InvalidRole_FallsBackToNoneWithOneDiagnostic()
        {
            var config = LaunchArgs.Parse(new[] { "-role", "banana" }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.None));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-role").And.Contain("'banana'"));
        }

        [Test]
        public void Parse_NumericRole_IsRejected()
        {
            // Enum.TryParse would have accepted "3"; the vocabulary is deliberately closed.
            var config = LaunchArgs.Parse(new[] { "-role", "3" }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.None));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
        }

        [TestCase("")]
        [TestCase("   ")]
        public void Parse_EmptyAddress_FallsBackToDefaultWithOneDiagnostic(string value)
        {
            var config = LaunchArgs.Parse(new[] { "-address", value }, out var diagnostics);

            Assert.That(config.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-address"));
        }

        [Test]
        public void Parse_EmptyListenAddress_FallsBackToDefaultWithOneDiagnostic()
        {
            var config = LaunchArgs.Parse(new[] { "-listen=" }, out var diagnostics);

            Assert.That(config.ListenAddress, Is.EqualTo("0.0.0.0"));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-listen"));
        }

        [TestCase("-5")]
        [TestCase("abc")]
        [TestCase("2.5")]
        public void Parse_InvalidAutoQuitSeconds_FallsBackToZeroWithOneDiagnostic(string value)
        {
            var config = LaunchArgs.Parse(new[] { "-autoQuitSeconds", value }, out var diagnostics);

            Assert.That(config.AutoQuitSeconds, Is.EqualTo(0));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-autoQuitSeconds").And.Contain("'" + value + "'"));
        }

        [Test]
        public void Parse_ZeroAutoQuitSeconds_IsValidAndSilent()
        {
            var config = LaunchArgs.Parse(new[] { "-autoQuitSeconds", "0" }, out var diagnostics);

            Assert.That(config.AutoQuitSeconds, Is.EqualTo(0));
            Assert.That(diagnostics.Count, Is.EqualTo(0), "Zero means 'stay up', not 'unparseable'.");
        }

        [Test]
        public void Parse_ExplicitlyEmptyTracePath_IsTheDefaultAndSilent()
        {
            var config = LaunchArgs.Parse(new[] { "-tracePath=" }, out var diagnostics);

            Assert.That(config.TracePath, Is.EqualTo(string.Empty));
            Assert.That(config.IsTracing, Is.False);
            Assert.That(diagnostics.Count, Is.EqualTo(0), "An empty trace path means 'no trace', which is legal.");
        }

[Test]
        public void Parse_NetworkImpairment_ReadsBothFlagSyntaxes()
        {
            var spaced = LaunchArgs.Parse(new[]
            {
                "-simDelayMs", "50", "-simJitterMs", "8", "-simLossPercent", "3",
            }, out var spacedDiagnostics);
            var joined = LaunchArgs.Parse(new[]
            {
                "-simDelayMs=50", "-simJitterMs=8", "-simLossPercent=3",
            }, out var joinedDiagnostics);

            Assert.That(joined, Is.EqualTo(spaced));
            Assert.That(joined.SimulatedDelayMs, Is.EqualTo(50));
            Assert.That(joined.SimulatedJitterMs, Is.EqualTo(8));
            Assert.That(joined.SimulatedLossPercent, Is.EqualTo(3));
            Assert.That(joined.SimulatedLossInterval, Is.Zero);
            Assert.That(joined.HasNetworkImpairment, Is.True);
            Assert.That(spacedDiagnostics, Is.Empty);
            Assert.That(joinedDiagnostics, Is.Empty);
        }

[Test]
        public void Parse_LossModesAreMutuallyExclusive_PercentageWinsAndReports()
        {
            var config = LaunchArgs.Parse(new[]
            {
                "-simLossPercent", "2", "-simLossInterval", "5",
            }, out var diagnostics);

            Assert.That(config.SimulatedLossPercent, Is.EqualTo(2));
            Assert.That(config.SimulatedLossInterval, Is.Zero);
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("mutually exclusive"));
        }


        [Test]
        public void Parse_InvalidNetworkImpairment_FallsBackAndReportsEachField()
        {
            var config = LaunchArgs.Parse(new[]
            {
                "-simDelayMs", "5001", "-simJitterMs", "-1",
                "-simLossPercent", "101", "-simLossInterval", "nope",
            }, out var diagnostics);

            Assert.That(config.HasNetworkImpairment, Is.False);
            Assert.That(diagnostics.Count, Is.EqualTo(4));
            Assert.That(diagnostics[0], Does.Contain("-simDelayMs"));
            Assert.That(diagnostics[1], Does.Contain("-simJitterMs"));
            Assert.That(diagnostics[2], Does.Contain("-simLossPercent"));
            Assert.That(diagnostics[3], Does.Contain("-simLossInterval"));
        }

[Test]
        public void Parse_NetworkImpairmentBoundaries_AreAccepted()
        {
            var percentage = LaunchArgs.Parse(new[]
            {
                "-simDelayMs", "5000", "-simJitterMs", "5000", "-simLossPercent", "100",
            }, out var percentageDiagnostics);
            var interval = LaunchArgs.Parse(new[]
            {
                "-simLossInterval", "1000000",
            }, out var intervalDiagnostics);

            Assert.That(percentage.SimulatedDelayMs, Is.EqualTo(5000));
            Assert.That(percentage.SimulatedJitterMs, Is.EqualTo(5000));
            Assert.That(percentage.SimulatedLossPercent, Is.EqualTo(100));
            Assert.That(percentage.SimulatedLossInterval, Is.Zero);
            Assert.That(interval.SimulatedLossPercent, Is.Zero);
            Assert.That(interval.SimulatedLossInterval, Is.EqualTo(1000000));
            Assert.That(percentageDiagnostics, Is.Empty);
            Assert.That(intervalDiagnostics, Is.Empty);
        }

        [Test]
        public void Parse_DanglingNetworkImpairmentFlags_ReportDiagnostics()
        {
            var config = LaunchArgs.Parse(new[]
            {
                "-simDelayMs", "-simJitterMs", "-simLossPercent", "-simLossInterval",
            }, out var diagnostics);

            Assert.That(config.HasNetworkImpairment, Is.False);
            Assert.That(diagnostics.Count, Is.EqualTo(4));
            for (int i = 0; i < diagnostics.Count; i++)
                Assert.That(diagnostics[i], Does.Contain("missing value"));
        }

        [Test]
        public void Parse_EachInvalidOccurrence_ProducesExactlyOneDiagnostic()
        {
            var config = LaunchArgs.Parse(new[] { "-port", "abc", "-port", "zzz", "-role", "banana" }, out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(7979));
            Assert.That(config.Role, Is.EqualTo(LaunchRole.None));
            Assert.That(diagnostics.Count, Is.EqualTo(3));
        }

        // ---- last occurrence wins -----------------------------------------------------

        [Test]
        public void Parse_LastOccurrenceWins()
        {
            var config = LaunchArgs.Parse(
                new[] { "-port", "8000", "-port", "9000", "-role", "host", "-role=client" },
                out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(9000));
            Assert.That(config.Role, Is.EqualTo(LaunchRole.Client));
            Assert.That(diagnostics.Count, Is.EqualTo(0));
        }

        [Test]
        public void Parse_LastOccurrenceInvalid_ResetsToDefaultRatherThanKeepingTheEarlierValue()
        {
            var config = LaunchArgs.Parse(new[] { "-port", "8000", "-port", "abc" }, out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(7979), "A later typo must not silently resurrect an overwritten value.");
            Assert.That(diagnostics.Count, Is.EqualTo(1));
        }

        [Test]
        public void Parse_EarlierOccurrenceInvalid_StillYieldsTheLaterValidValue()
        {
            var config = LaunchArgs.Parse(new[] { "-port", "abc", "-port", "8000" }, out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(8000));
            Assert.That(diagnostics.Count, Is.EqualTo(1), "The bad occurrence is still reported.");
        }

        // ---- dangling flags -----------------------------------------------------------

        [Test]
        public void Parse_DanglingFlagAtEndOfArgv_ReportsMissingValue()
        {
            var config = LaunchArgs.Parse(new[] { "-role", "server", "-port" }, out var diagnostics);

            Assert.That(config.Role, Is.EqualTo(LaunchRole.Server));
            Assert.That(config.Port, Is.EqualTo(7979));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-port").And.Contain("missing value"));
        }

        [Test]
        public void Parse_DanglingFlagFollowedByAnotherFlag_DoesNotSwallowIt()
        {
            var config = LaunchArgs.Parse(new[] { "-port", "-role", "client" }, out var diagnostics);

            Assert.That(config.Port, Is.EqualTo(7979));
            Assert.That(config.Role, Is.EqualTo(LaunchRole.Client), "The following flag must still be parsed.");
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("-port").And.Contain("missing value"));
        }

        [Test]
        public void Parse_EveryFlagDangling_ReportsOneDiagnosticEach()
        {
            var config = LaunchArgs.Parse(
                new[] { "-role", "-address", "-port", "-listen", "-tracePath", "-autoQuitSeconds" },
                out var diagnostics);

            Assert.That(config, Is.EqualTo(LaunchConfig.Default));
            Assert.That(diagnostics.Count, Is.EqualTo(6));
        }

        [Test]
        public void Parse_NegativeLookingValue_IsConsumedAsAValueNotTreatedAsAFlag()
        {
            // "-5" has no letter after the dash, so it is a value — and an invalid one.
            var config = LaunchArgs.Parse(new[] { "-autoQuitSeconds", "-5" }, out var diagnostics);

            Assert.That(config.AutoQuitSeconds, Is.EqualTo(0));
            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0], Does.Contain("'-5'"), "The value was read, not skipped as a flag.");
        }

        // ---- determinism --------------------------------------------------------------

        [Test]
        public void Parse_IsDeterministic()
        {
            var argv = new[]
            {
                "-role", "server", "-port", "abc", "-listen", "0.0.0.0",
                "-address", "", "-tracePath", "/tmp/a.ndjson", "-autoQuitSeconds", "-3",
            };

            var first = LaunchArgs.Parse(argv, out var firstDiagnostics);
            var second = LaunchArgs.Parse(argv, out var secondDiagnostics);

            Assert.That(second, Is.EqualTo(first));
            Assert.That(second.GetHashCode(), Is.EqualTo(first.GetHashCode()));
            Assert.That(secondDiagnostics, Is.EqualTo(firstDiagnostics));
            Assert.That(firstDiagnostics.Count, Is.EqualTo(3));
        }

        [Test]
        public void Parse_DiagnosticsAreOrderedByAppearance()
        {
            LaunchArgs.Parse(new[] { "-role", "banana", "-port", "abc" }, out var diagnostics);

            Assert.That(diagnostics.Count, Is.EqualTo(2));
            Assert.That(diagnostics[0], Does.Contain("-role"));
            Assert.That(diagnostics[1], Does.Contain("-port"));
        }

        [Test]
        public void Parse_UnderGermanCulture_StillReadsInvariantNumbers()
        {
            RunInCulture("de-DE", () =>
            {
                var config = LaunchArgs.Parse(new[] { "-port", "7005", "-autoQuitSeconds", "30" }, out var diagnostics);

                Assert.That(config.Port, Is.EqualTo(7005));
                Assert.That(config.AutoQuitSeconds, Is.EqualTo(30));
                Assert.That(diagnostics.Count, Is.EqualTo(0));
            });
        }

        [Test]
        public void Parse_UnderTurkishCulture_StillRecognisesUppercasedFlags()
        {
            // "LISTEN".ToLower() is "lısten" under tr-TR; ordinal comparison is what saves us.
            RunInCulture("tr-TR", () =>
            {
                var config = LaunchArgs.Parse(new[] { "-LISTEN", "127.0.0.3" }, out var diagnostics);

                Assert.That(config.ListenAddress, Is.EqualTo("127.0.0.3"));
                Assert.That(diagnostics.Count, Is.EqualTo(0));
            });
        }

        // ---- helpers ------------------------------------------------------------------

        static void AssertFullyPopulated(LaunchConfig config)
        {
            Assert.That(config.Role, Is.EqualTo(LaunchRole.Host));
            Assert.That(config.Address, Is.EqualTo("10.0.0.5"));
            Assert.That(config.Port, Is.EqualTo(7000));
            Assert.That(config.ListenAddress, Is.EqualTo("192.168.1.10"));
            Assert.That(config.TracePath, Is.EqualTo("/tmp/session.ndjson"));
            Assert.That(config.AutoQuitSeconds, Is.EqualTo(30));
            Assert.That(config.IsTracing, Is.True);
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
