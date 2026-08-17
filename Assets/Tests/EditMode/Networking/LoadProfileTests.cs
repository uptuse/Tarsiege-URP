using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    public sealed class LoadProfileTests
    {
        sealed class Sink
        {
            public readonly List<PlayerCommand> Commands = new List<PlayerCommand>();

            public void Enqueue(in PlayerCommand command) => Commands.Add(command);
        }

        static List<PlayerCommand> Run(LoadProfile profile, ulong seed, int ticks)
        {
            var sink = new Sink();
            var driver = new LoadDriver(profile, seed, sink.Enqueue);
            uint end = 1000U + (uint)ticks;
            for (uint tick = 1000U; tick < end; tick++)
                Assert.That(driver.TryAdvance(tick), Is.True);
            return sink.Commands;
        }

        [Test]
        public void SameSeedProducesTheSameQuantizedCommandStream()
        {
            var profile = new LoadProfile();

            List<PlayerCommand> first = Run(profile, 0x123456789ABCDEF0UL, 512);
            List<PlayerCommand> second = Run(profile, 0x123456789ABCDEF0UL, 512);

            Assert.That(second, Is.EqualTo(first));
        }

        [Test]
        public void SeedSelectsARealStreamRatherThanDecoratingTheManifest()
        {
            var profile = new LoadProfile();
            List<PlayerCommand> first = Run(profile, 1UL, 128);
            List<PlayerCommand> second = Run(profile, 2UL, 128);

            Assert.That(second, Is.Not.EqualTo(first));
        }

        [Test]
        public void OneTickCanInvokeTheCommandEnqueueSeamOnlyOnce()
        {
            var sink = new Sink();
            var driver = new LoadDriver(new LoadProfile(), 77UL, sink.Enqueue);

            Assert.That(driver.TryAdvance(500), Is.True);
            Assert.That(driver.TryAdvance(500), Is.False,
                "a second render frame observing the same simulation tick must be inert");
            Assert.That(driver.TryAdvance(501), Is.True);

            Assert.That(sink.Commands.Count, Is.EqualTo(2));
            Assert.That(sink.Commands[0].Tick, Is.EqualTo(500));
            Assert.That(sink.Commands[1].Tick, Is.EqualTo(501));
            Assert.That(driver.EmittedCount, Is.EqualTo(2UL));
        }

        [Test]
        public void AThrowingEnqueueSeamCannotCauseTheSameTickToBeEmittedTwice()
        {
            int calls = 0;
            void ThrowAfterAccept(in PlayerCommand command)
            {
                calls++;
                throw new InvalidOperationException("observer failed after accepting command");
            }

            var driver = new LoadDriver(new LoadProfile(), 78UL, ThrowAfterAccept);
            Assert.Throws<InvalidOperationException>(() => driver.TryAdvance(600));
            Assert.That(driver.TryAdvance(600), Is.False);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(driver.EmittedCount, Is.EqualTo(1UL));
        }

        [Test]
        public void SkippedOrRegressedTicksFailClosedWithoutBackfillingOrReordering()
        {
            var sink = new Sink();
            var driver = new LoadDriver(new LoadProfile(), 9UL, sink.Enqueue);
            driver.TryAdvance(uint.MaxValue);
            driver.TryAdvance(0U);

            Assert.Throws<InvalidOperationException>(() => driver.TryAdvance(2U));
            Assert.Throws<InvalidOperationException>(() => driver.TryAdvance(uint.MaxValue));
            Assert.That(sink.Commands.Count, Is.EqualTo(2),
                "a bad tick must not synthesize a missing command or touch the enqueue seam");
        }

        [Test]
        public void EveryEmittedCommandUsesTheCanonicalPlayerCommandRanges()
        {
            var profile = new LoadProfile(moveMagnitude: PlayerCommand.MoveUnit);
            List<PlayerCommand> commands = Run(profile, 0xCAFEUL, 2048);

            foreach (PlayerCommand command in commands)
            {
                Assert.That(command.ValidateFields(), Is.EqualTo(SimDiagnosticCode.None));
                Assert.That(command.MoveX * command.MoveX + command.MoveY * command.MoveY,
                            Is.LessThanOrEqualTo(PlayerCommand.MoveUnit * PlayerCommand.MoveUnit));
                Assert.That(command.Pitch, Is.InRange(
                    (short)-PlayerCommand.MaxPitchUnits, PlayerCommand.MaxPitchUnits));
                Assert.That((byte)command.Buttons & ~(byte)CommandButton.DefinedMask, Is.Zero);
                Assert.That(command.WeaponSlot, Is.InRange((byte)0, PlayerCommand.MaxWeaponSlot));
            }
        }

        [Test]
        public void PressedButtonsAreDerivedOnlyFromThePreviousLevel()
        {
            var sink = new Sink();
            var profile = new LoadProfile(
                movementSegmentTicks: 1,
                firePeriodTicks: 4, fireHeldTicks: 2,
                jetPeriodTicks: 0, jetHeldTicks: 0,
                skiPeriodTicks: 0, skiHeldTicks: 0,
                relevanceChurnTicks: 2,
                weaponSwitchTicks: 0, weaponSlotCount: 0);
            var driver = new LoadDriver(profile, 123UL, sink.Enqueue);
            CommandButton previous = CommandButton.None;
            bool sawHeldRepeat = false;
            bool sawPressed = false;

            for (uint tick = 1; tick <= 16; tick++)
            {
                driver.TryAdvance(tick);
                CommandButton current = driver.LastCommand.Buttons;
                CommandButton expected = ButtonEdges.Pressed(current, previous);
                Assert.That(driver.LastPressedButtons, Is.EqualTo(expected));
                if ((current & previous & CommandButton.Fire) != 0)
                {
                    sawHeldRepeat = true;
                    Assert.That(
                        driver.LastPressedButtons & CommandButton.Fire,
                        Is.EqualTo(CommandButton.None),
                        "a repeated held level must not synthesize another pressed edge");
                }
                if ((driver.LastPressedButtons & CommandButton.Fire) != 0) sawPressed = true;
                previous = current;
            }

            Assert.That(sawHeldRepeat, Is.True);
            Assert.That(sawPressed, Is.True);
        }

        [Test]
        public void B1RetirementRemainsBlockedUntilTheFrozenArchiveCanBeReproduced()
        {
            Assert.That(LoadDriver.LegacyB1RetirementBlocked, Is.True);
            StringAssert.Contains("Frozen B1 archive reproduction is unavailable",
                                 LoadDriver.LegacyB1RetirementReason);

            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            Assert.That(File.Exists(Path.Combine(
                root, "Assets/Scripts/Networking/Evidence/B1ScenarioCoordinator.cs")), Is.True,
                "do not retire the legacy producer before replacement equivalence is measured");
        }

/// <summary>
        /// Production composition supplies two clocks: NGO's local cadence decides whether the
        /// builder may emit, while the canonical authority estimate is the tick written to wire.
        /// </summary>
        [Test]
        public void ProductionBuilderPreservesCanonicalTickAndSequence()
        {
            var driver = new LoadDriver(new LoadProfile(), 99UL);

            Assert.That(driver.TryBuild(
                driverTick: 500U,
                commandTick: 9000U,
                sequence: ushort.MaxValue,
                out PlayerCommand first), Is.True);
            Assert.That(first.Tick, Is.EqualTo(9000U));
            Assert.That(first.Sequence, Is.EqualTo(ushort.MaxValue));

            Assert.That(driver.TryBuild(
                driverTick: 500U,
                commandTick: 9001U,
                sequence: 0,
                out _), Is.False,
                "a duplicate render observation of one NGO tick must not mint a command");

            Assert.That(driver.TryBuild(
                driverTick: 501U,
                commandTick: 9002U,
                sequence: 0,
                out PlayerCommand wrapped), Is.True);
            Assert.That(wrapped.Tick, Is.EqualTo(9002U),
                "the authority stamp may hold or skip independently of the local cadence");
            Assert.That(wrapped.Sequence, Is.Zero,
                "the owner-minted ushort sequence wraps without widening or remapping");
        }

        [Test]
        public void ProductionBuilderAcceptsDriverTickWrapButRefusesAGap()
        {
            var driver = new LoadDriver(new LoadProfile(), 100UL);

            Assert.That(driver.TryBuild(
                uint.MaxValue, 7U, 1, out _), Is.True);
            Assert.That(driver.TryBuild(
                0U, 7U, 2, out _), Is.True,
                "the local cadence uses TickMath and must cross uint wrap");
            Assert.Throws<InvalidOperationException>(() =>
                driver.TryBuild(2U, 8U, 3, out _));
        }

        [Test]
        public void LoadDriverCommandLineIsExplicitAndConflictsWithLegacyB1()
        {
            Assert.That(LoadDriverConfig.TryParse(
                Array.Empty<string>(), out LoadDriverConfig absent, out string absentError),
                Is.True);
            Assert.That(absent.Enabled, Is.False);
            Assert.That(absentError, Is.Null);

            string[] valid =
            {
                "--role=client",
                "--loadProfile=scale-v1",
                "--loadCondition=rtt-100-c64",
                "--loadSeed", "18446744073709551615",
                "--loadClientIndex=64",
            };
            Assert.That(LoadDriverConfig.TryParse(
                valid, out LoadDriverConfig parsed, out string error), Is.True, error);
            Assert.That(parsed.Enabled, Is.True);
            Assert.That(parsed.Seed, Is.EqualTo(ulong.MaxValue));
            Assert.That(parsed.ClientIndex, Is.EqualTo(64));
            Assert.That(parsed.Profile, Is.EqualTo(LoadDriverConfig.ScaleProfile));
            Assert.That(parsed.Condition, Is.EqualTo("rtt-100-c64"));

            string[] competing =
            {
                "--loadProfile=scale-v1", "--loadCondition=rtt-50-c08",
                "--loadSeed=1", "--loadClientIndex=1",
                "--b1Scenario=course-combat",
            };
            Assert.That(LoadDriverConfig.TryParse(
                competing, out _, out string conflict), Is.False);
            StringAssert.Contains("cannot run beside", conflict);

            Assert.That(LoadDriverConfig.TryParse(
                new[] { "--loadProfile=scale-v1", "--loadSeed=1" },
                out _, out string missingIndex), Is.False);
            StringAssert.Contains("loadCondition", missingIndex);
        }

        [TestCase("scale-v1", "rtt-50-c08")]
        [TestCase("scale-v1", "rtt-100-c08")]
        [TestCase("scale-v1", "rtt-50-c16")]
        [TestCase("scale-v1", "rtt-100-c16")]
        [TestCase("scale-v1", "rtt-50-c32")]
        [TestCase("scale-v1", "rtt-100-c32")]
        [TestCase("scale-v1", "rtt-50-c64")]
        [TestCase("scale-v1", "rtt-100-c64")]
        [TestCase("scale-v1", "soak-64-wrap")]
        [TestCase("quiet-v1", "quiet-c01")]
        [TestCase("traversal-v1", "traversal-c64")]
        public void LoadDriverProfileConditionPairsAreClosed(string profile, string condition)
        {
            string[] arguments =
            {
                "--loadProfile=" + profile,
                "--loadCondition=" + condition,
                "--loadSeed=9",
                "--loadClientIndex=1",
            };
            Assert.That(LoadDriverConfig.TryParse(
                arguments, out LoadDriverConfig parsed, out string error), Is.True, error);
            Assert.That(parsed.Profile, Is.EqualTo(profile));
            Assert.That(parsed.Condition, Is.EqualTo(condition));

            arguments[1] = "--loadCondition=undeclared";
            Assert.That(LoadDriverConfig.TryParse(
                arguments, out _, out string rejected), Is.False);
            StringAssert.Contains("not declared", rejected);
        }

        /// <summary>
        /// The ENGINEERING-ONLY >64 ceiling-probe cells. They are declared so a target
        /// build can be asked where it breaks past ADR-0004's design point; everything
        /// adjacent to them stays refused, so widening the allowlist did not open a
        /// family of cells, only two named ones.
        /// </summary>
        [TestCase("scale-v1", "rtt-50-c96")]
        [TestCase("scale-v1", "rtt-50-c128")]
        public void CeilingProbeConditionsAreDeclaredForTheScaleProducer(
            string profile, string condition)
        {
            string[] arguments =
            {
                "--loadProfile=" + profile,
                "--loadCondition=" + condition,
                "--loadSeed=9",
                "--loadClientIndex=1",
            };
            Assert.That(LoadDriverConfig.TryParse(
                arguments, out LoadDriverConfig parsed, out string error), Is.True, error);
            Assert.That(parsed.Condition, Is.EqualTo(condition));
        }

        [TestCase("rtt-100-c96")]
        [TestCase("rtt-100-c128")]
        [TestCase("rtt-50-c256")]
        [TestCase("rtt-50-c192")]
        [TestCase("rtt-50-c96-extra")]
        [TestCase("ceiling-50-c96")]
        public void CeilingWideningStaysNarrow(string condition)
        {
            string[] arguments =
            {
                "--loadProfile=scale-v1",
                "--loadCondition=" + condition,
                "--loadSeed=9",
                "--loadClientIndex=1",
            };
            Assert.That(LoadDriverConfig.TryParse(
                arguments, out _, out string rejected), Is.False,
                condition + " must not be a declared condition");
            StringAssert.Contains("not declared", rejected);
        }

        [TestCase("quiet-v1", "rtt-50-c96")]
        [TestCase("traversal-v1", "rtt-50-c128")]
        public void CeilingConditionsDoNotPairWithTheOtherProducers(
            string profile, string condition)
        {
            string[] arguments =
            {
                "--loadProfile=" + profile,
                "--loadCondition=" + condition,
                "--loadSeed=9",
                "--loadClientIndex=1",
            };
            Assert.That(LoadDriverConfig.TryParse(arguments, out _, out _), Is.False);
        }

        [Test]
        public void QuietProfileEmitsOnlyTickAndSequence()
        {
            List<PlayerCommand> commands = Run(
                LoadProfile.ForProfile(LoadDriverConfig.QuietProfile), 0xBEEFUL, 1024);
            foreach (PlayerCommand command in commands)
            {
                Assert.That(command.MoveX, Is.Zero);
                Assert.That(command.MoveY, Is.Zero);
                Assert.That(command.Yaw, Is.Zero);
                Assert.That(command.Pitch, Is.Zero);
                Assert.That(command.Buttons, Is.EqualTo(CommandButton.None));
                Assert.That(command.WeaponSlot, Is.Zero);
            }
        }

        [Test]
        public void TraversalProfileIsDeterministicAndCannotFireOrSwitchWeapons()
        {
            LoadProfile profile = LoadProfile.ForProfile(LoadDriverConfig.TraversalProfile);
            List<PlayerCommand> first = Run(profile, 0x1234UL, 1024);
            List<PlayerCommand> second = Run(profile, 0x1234UL, 1024);

            Assert.That(second, Is.EqualTo(first));
            Assert.That(first.Exists(command => command.MoveX != 0 || command.MoveY != 0), Is.True);
            Assert.That(first.Exists(command => command.Yaw != 0 || command.Pitch != 0), Is.True);
            Assert.That(first.Exists(command =>
                (command.Buttons & (CommandButton.Jet | CommandButton.Ski)) != 0), Is.True);
            Assert.That(first.TrueForAll(command =>
                (command.Buttons & CommandButton.Fire) == 0), Is.True);
            Assert.That(first.TrueForAll(command => command.WeaponSlot == 0), Is.True);
        }

        [Test]
        public void ProductionLoadDriverBindsProfileAndEmitsRegisteredEcho()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string source = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));
            StringAssert.Contains("LoadProfile.ForProfile(config.Profile)", source);
            StringAssert.Contains("RecordEvidence(\"load_profile_active\"", source);
            foreach (string field in new[] { "profile", "condition", "client_index", "seed" })
                StringAssert.Contains("(\"" + field + "\",", source);

            string registry = File.ReadAllText(Path.Combine(
                root, "Tools/boundary/a2/trace-events.tsv"));
            StringAssert.Contains("load_profile_active\t1\tclient", registry);
        }

        [Test]
        public void HumanAndLoadBuildersJoinOnePostBuildPipeline()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string source = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            int sendStart = source.IndexOf("void SendOneCommand()", StringComparison.Ordinal);
            int submitStart = source.IndexOf(
                "void SubmitBuiltCommand(in PlayerCommand command)", StringComparison.Ordinal);
            int submitEnd = source.IndexOf(
                "uint NextCommandTick()", submitStart, StringComparison.Ordinal);
            Assert.That(sendStart, Is.GreaterThan(0));
            Assert.That(submitStart, Is.GreaterThan(sendStart));
            Assert.That(submitEnd, Is.GreaterThan(submitStart));

            string build = source.Substring(sendStart, submitStart - sendStart);
            StringAssert.Contains("_loadDriver.TryBuild(", build);
            StringAssert.Contains("command = new PlayerCommand(", build);
            Assert.That(Count(build, "SubmitBuiltCommand(in command)"), Is.EqualTo(1),
                "both mutually exclusive builders must join one post-build call");

            string submit = source.Substring(submitStart, submitEnd - submitStart);
            foreach (string required in new[]
                     {
                         "PushSendHistory(command)",
                         "PredictionController?.SubmitCommand(command)",
                         "RecordEvidence(\"command_sent\"",
                         "SubmitInputRpc("
                     })
                StringAssert.Contains(required, submit,
                    "the shared post-build path lost " + required);
        }

        [Test]
        public void OneCadenceObservationYieldsOneDriverTickAndADuplicateYieldsNone()
        {
            // Requirement 2's behavioural half, at the site that now owns cardinality: one
            // observation in, one driver tick out; a repeat costs nothing at all.
            var cadence = new LoadDriverCadence();
            var accepted = new List<uint>();
            foreach ((bool net, uint observed) in new[]
                     {
                         (true, 100U), (true, 100U), (true, 101U), (true, 102U)
                     })
                if (cadence.TryAdvance(net, observed, out uint driverTick))
                    accepted.Add(driverTick);

            Assert.That(accepted, Is.EqualTo(new List<uint> { 1U, 2U, 3U }),
                "a duplicate observation must not consume a driver tick");
            Assert.That(cadence.SourceChangeCount, Is.Zero);
            Assert.That(cadence.DiscontinuityCount, Is.Zero);

            // And the ticks it did hand out are exactly what the driver accepts.
            var driver = new LoadDriver(new LoadProfile(), 7UL);
            ushort sequence = 0;
            foreach (uint driverTick in accepted)
            {
                sequence++;
                Assert.That(
                    driver.TryBuild(driverTick, 500U + driverTick, sequence, out _), Is.True);
            }
            Assert.That(driver.EmittedCount, Is.EqualTo(3UL));
        }

        [Test]
        public void ACadenceSourceSwitchRebasesInsteadOfFailingTheDriverClosed()
        {
            // The wall-clock fallback and the NGO tick cadence are different clocks. Switching
            // between them is not a skipped command, and must not be reported as one.
            var cadence = new LoadDriverCadence();
            var observations = new (bool Net, uint Observed)[]
            {
                (false, 7U), (true, 41213U), (true, 41214U)
            };

            var accepted = new List<uint>();
            foreach ((bool net, uint observed) in observations)
                if (cadence.TryAdvance(net, observed, out uint driverTick))
                    accepted.Add(driverTick);

            Assert.That(accepted, Is.EqualTo(new List<uint> { 1U, 2U, 3U }));
            Assert.That(cadence.SourceChangeCount, Is.EqualTo(1),
                "the switch is counted, not swallowed");
            Assert.That(cadence.DiscontinuityCount, Is.Zero);

            var translated = new LoadDriver(new LoadProfile(), 11UL);
            ushort sequence = 0;
            foreach (uint driverTick in accepted)
            {
                sequence++;
                Assert.That(
                    translated.TryBuild(driverTick, 900U + driverTick, sequence, out _), Is.True);
            }

            // NON-VACUITY: the same raw observations, fed straight to the driver, are exactly
            // the crash this translator exists to remove. Without this half the test would
            // still pass if the throw had never been reachable.
            var raw = new LoadDriver(new LoadProfile(), 11UL);
            Assert.That(raw.TryBuild(7U, 901U, 1, out _), Is.True);
            Assert.Throws<InvalidOperationException>(
                () => raw.TryBuild(41213U, 902U, 2, out _),
                "feeding the driver two different clocks must still fail closed");
        }

        [Test]
        public void AJumpingNetworkTickIsRebasedAndCounted()
        {
            // NGO resets its own tick system when a client hitches past its 200 ms threshold
            // (NetworkTimeSystem.Advance -> NetworkTickSystem.Reset), after which LocalTime.Tick
            // jumps forward or backward with the subscription perfectly healthy. That is a
            // shipping-client path, not a harness artefact.
            var cadence = new LoadDriverCadence();
            var accepted = new List<uint>();
            foreach (uint observed in new[] { 500U, 600U, 401U })
                if (cadence.TryAdvance(true, observed, out uint driverTick))
                    accepted.Add(driverTick);

            Assert.That(accepted, Is.EqualTo(new List<uint> { 1U, 2U, 3U }));
            Assert.That(cadence.DiscontinuityCount, Is.EqualTo(2),
                "a forward jump and a regression are both discontinuities");
            Assert.That(cadence.SourceChangeCount, Is.Zero);
        }

        [Test]
        public void OneMintPerSentCommandIsStructural()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string source = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            int sendStart = source.IndexOf("void SendOneCommand()", StringComparison.Ordinal);
            int submitStart = source.IndexOf(
                "void SubmitBuiltCommand(in PlayerCommand command)", StringComparison.Ordinal);
            Assert.That(sendStart, Is.GreaterThan(0));
            Assert.That(submitStart, Is.GreaterThan(sendStart));
            string build = source.Substring(sendStart, submitStart - sendStart);

            int decide = build.IndexOf("TryTakeLoadDriverTick(", StringComparison.Ordinal);
            int mint = build.IndexOf("_commandTick = NextCommandTick()", StringComparison.Ordinal);
            Assert.That(decide, Is.GreaterThan(-1));
            Assert.That(mint, Is.GreaterThan(-1));
            Assert.That(decide, Is.LessThan(mint),
                "the estimator issues one stamp per send and never revises it, so a duplicate " +
                "observation must be refused BEFORE the mint or it burns a slew step on a " +
                "command that is never sent");

            Assert.That(Count(build, "_commandTick = NextCommandTick()"), Is.EqualTo(1),
                "one send mints exactly one tick");
            Assert.That(Count(build, "return;"), Is.EqualTo(2),
                "exactly two refusals: the cadence duplicate before the mint, and the " +
                "driver's own belt-and-braces guard");
            Assert.That(build.Contains("CurrentLoadDriverTick"), Is.False,
                "the driver tick must come from the clock that GATED this send, not from " +
                "whichever clock happens to be reachable");
        }

        static int Count(string text, string value)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(value, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += value.Length;
            }
            return count;
        }

    }
}
