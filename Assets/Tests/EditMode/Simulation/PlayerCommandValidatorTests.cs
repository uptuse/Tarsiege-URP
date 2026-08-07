using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-1 — per-client command admission: the tick window, the bounded dedup register, and the
    /// integer rate buckets.
    /// </summary>
    public sealed class PlayerCommandValidatorTests
    {
        const ushort TickRate = 60;

        static PlayerCommandValidator NewValidator() =>
            new PlayerCommandValidator(
                TickRate, CommandAcceptanceWindow.Default, CommandAcceptanceLimits.Default);

        static PlayerCommand At(uint tick, ushort sequence) =>
            new PlayerCommand(tick, sequence, 0, 0, 0, 0, CommandButton.None, 0);

        /// <summary>
        /// THE INVARIANT THAT MAKES BOUNDED DEDUP SOUND. The tick window is checked BEFORE
        /// dedup, so nothing reaching the register can be further than the window's span; if
        /// anyone widens the window past 64 the register silently stops being sufficient.
        /// </summary>
        [Test]
        public void DedupWindow_StrictlyContains_TheAcceptanceWindow()
        {
            Assert.That(CommandAcceptanceWindow.Default.SpanTicks,
                        Is.LessThan(PlayerCommandValidator.DedupWindowBits));
            Assert.That(CommandAcceptanceWindow.Default.SpanTicks, Is.EqualTo(12 + 12 + 1),
                        "D-3 M2 retuned FutureTicks 8 -> 12; the span moved with it and the " +
                        "constraint is re-verified AT the new value, not inherited from the old");
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new PlayerCommandValidator(
                    TickRate,
                    new CommandAcceptanceWindow(200, 200),
                    CommandAcceptanceLimits.Default),
                "a window the register cannot cover must be refused at construction");
        }

        /// <summary>
        /// D-3 M2 (OQ-3). The number is measured, so the test states what it is measured against
        /// rather than restating the literal: 12 is the first value strictly above the observed
        /// max of 11 across two independent B1 matrices, whose p99 under impairment was 9-10.
        /// The accepted-command p99 that reads 7-8 is right-censored at this very field and must
        /// never be the source for it.
        /// </summary>
        [Test]
        public void FutureTicksIsTwelve_MeasuredWithOneTickOfMarginOverTheObservedMax()
        {
            const int observedMaxAcrossBothMatrices = 11;
            Assert.That(CommandAcceptanceWindow.Default.FutureTicks,
                        Is.EqualTo(observedMaxAcrossBothMatrices + 1));
            Assert.That(CommandAcceptanceWindow.Default.FutureTicks,
                        Is.EqualTo(CommandAcceptanceWindow.Default.StaleTicks),
                        "the retune also made the window symmetric; if StaleTicks ever moves, " +
                        "this pairing is a decision to re-make, not a coincidence to preserve");
        }

        [Test]
        public void StaleTicksIsTwelveNotSixteen()
        {
            // §C2 lists BOTH "max rollback depth 16" and "max accepted rewind 12"; they are
            // different quantities and taking the larger would admit a command outside the
            // window the rest of the design budgets for.
            Assert.That(CommandAcceptanceWindow.Default.StaleTicks, Is.EqualTo(12));
        }

        [Test]
        public void WindowBoundariesAreInclusiveExactlyOnce()
        {
            // EXPRESSED RELATIVE TO THE WINDOW, not to its current numbers. D-3 M2 retuned
            // FutureTicks 8 -> 12 and these assertions failed on the literals — which was the
            // right kind of failure (a boundary moved) reported in the wrong place (a test about
            // inclusivity, not about the value). Written this way the test asserts what it is
            // named for, and `FutureTicksIsTwelve_MeasuredWithOneTickOfMarginOverTheObservedMax`
            // is the single place the VALUE is pinned.
            var window = CommandAcceptanceWindow.Default;
            const uint server = 1000;
            uint future = window.FutureTicks;
            uint stale = window.StaleTicks;

            Assert.That(TickWindow.IsWithin(server, server, window, out _), Is.True);
            Assert.That(TickWindow.IsWithin(server, server + future, window, out _), Is.True,
                        "the future edge is INCLUSIVE");
            Assert.That(TickWindow.IsWithin(server, server + future + 1, window, out SimDiagnosticCode f), Is.False);
            Assert.That(f, Is.EqualTo(SimDiagnosticCode.CommandFuture));
            Assert.That(TickWindow.IsWithin(server, server - stale, window, out _), Is.True,
                        "the stale edge is INCLUSIVE");
            Assert.That(TickWindow.IsWithin(server, server - stale - 1, window, out SimDiagnosticCode s), Is.False);
            Assert.That(s, Is.EqualTo(SimDiagnosticCode.CommandStale));
        }

        [Test]
        public void TheWindowSurvivesTheUintWrap()
        {
            // The naive form inverts here: at serverTick 0xFFFFFFFE every command from the next
            // 12 ticks reads as ~4.3 billion ticks stale, so a long-running match would
            // disconnect every client at once rather than degrade.
            var window = CommandAcceptanceWindow.Default;
            Assert.That(TickWindow.IsWithin(0xFFFF_FFFEu, 2u, window, out _), Is.True);
            Assert.That(TickWindow.IsWithin(2u, 0xFFFF_FFFEu, window, out _), Is.True);
        }

        [Test]
        public void ADuplicateSequenceIsReportedAsDuplicateAndNotAsFailure()
        {
            PlayerCommandValidator validator = NewValidator();
            Assert.That(validator.Accept(At(100, 10), 100).Accepted, Is.True);

            CommandValidationResult again = validator.Accept(At(100, 10), 100);
            Assert.That(again.Accepted, Is.False);
            Assert.That(again.WasDuplicate, Is.True);
            Assert.That(again.Code, Is.EqualTo(SimDiagnosticCode.CommandDuplicate));
        }

        [Test]
        public void RedundantCopiesOfAlreadySeenCommandsAreDuplicatesNotRateViolations()
        {
            // Three of every four commands in a HEALTHY §C2 stream are duplicates. Charging
            // them would throttle a client doing exactly what the protocol asks — which is why
            // dedup precedes the rate budget.
            PlayerCommandValidator validator = NewValidator();
            for (ushort seq = 1; seq <= 30; seq++)
            {
                // BeginTick is the CALLER's obligation, once per server tick, and skipping it
                // is why this test failed the first time it ran: without a grant the bucket is
                // whatever the burst seeded and a healthy stream trips the rate limit.
                validator.BeginTick();
                Assert.That(validator.Accept(At(1000u + seq, seq), 1000u + seq).Accepted, Is.True,
                    "seq " + seq + " is a NEW command in a healthy stream and must be accepted");
            }

            for (ushort seq = 27; seq <= 30; seq++)
            {
                CommandValidationResult r = validator.Accept(At(1000u + seq, seq), 1030);
                Assert.That(r.WasDuplicate, Is.True, "seq " + seq);
                Assert.That(r.Code, Is.EqualTo(SimDiagnosticCode.CommandDuplicate));
            }
        }

        [Test]
        public void AnOutOfOrderButUnseenSequenceInsideTheRegisterIsAccepted()
        {
            PlayerCommandValidator validator = NewValidator();
            Assert.That(validator.Accept(At(1000, 10), 1000).Accepted, Is.True);
            Assert.That(validator.Accept(At(1005, 15), 1005).Accepted, Is.True);
            // 12 arrives late but is inside both the tick window and the register.
            Assert.That(validator.Accept(At(1002, 12), 1005).Accepted, Is.True);
            Assert.That(validator.Accept(At(1002, 12), 1005).WasDuplicate, Is.True);
        }

        [Test]
        public void FieldRangeIsCheckedBeforeTheWindow()
        {
            // Check order is part of the contract: the field range is a pure function of the
            // command and is independent of everything else, so it is reported first even when
            // the command is also outside the window.
            PlayerCommandValidator validator = NewValidator();
            var bad = new PlayerCommand(50_000, 1, sbyte.MinValue, 0, 0, 0, CommandButton.None, 0);
            Assert.That(validator.Accept(bad, 1000).Code,
                        Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
        }

        [Test]
        public void AFutureCommandBeyondTheWindowIsRefusedWithCommandFuture()
        {
            PlayerCommandValidator validator = NewValidator();
            const uint server = 1000;
            uint beyond = server + CommandAcceptanceWindow.Default.FutureTicks + 1;
            Assert.That(validator.Accept(At(beyond, 1), server).Code,
                        Is.EqualTo(SimDiagnosticCode.CommandFuture));
        }

        [Test]
        public void AStaleCommandBeyondTheWindowIsRefusedWithCommandStale()
        {
            PlayerCommandValidator validator = NewValidator();
            Assert.That(validator.Accept(At(987, 1), 1000).Code,
                        Is.EqualTo(SimDiagnosticCode.CommandStale));
        }

        [Test]
        public void TheByteBudgetIsChargedBeforeParsingAndRefusesWithCommandByteLimit()
        {
            // A byte budget charged only on a successful parse is a budget an attacker never
            // touches. The bucket starts full at BurstBytes and is not granted here, so a flood
            // inside one tick must eventually refuse.
            PlayerCommandValidator validator = NewValidator();
            int accepted = 0;
            for (int i = 0; i < 1000; i++)
            {
                if (validator.ChargePacketBytes(PlayerCommandPacketCodec.ByteSize) !=
                    SimDiagnosticCode.None)
                    break;
                accepted++;
            }
            Assert.That(accepted, Is.GreaterThan(0), "a joining client must not be pre-throttled");
            Assert.That(accepted, Is.LessThan(1000), "the byte budget must actually bound a flood");
            Assert.That(validator.ChargePacketBytes(PlayerCommandPacketCodec.ByteSize),
                        Is.EqualTo(SimDiagnosticCode.CommandByteLimit));
        }

        [Test]
        public void ARateRejectionIsTerminalForThatSequence()
        {
            // Rejected-but-remembered: un-marking the sequence would let a rate-limited client
            // replay it indefinitely, each attempt costing the server a fresh window check.
            PlayerCommandValidator validator = NewValidator();
            ushort seq = 1;
            uint tick = 1000;
            SimDiagnosticCode last = SimDiagnosticCode.None;
            for (int i = 0; i < 4096; i++)
            {
                CommandValidationResult r = validator.Accept(At(tick, seq), tick);
                last = r.Code;
                if (!r.Accepted && r.Code == SimDiagnosticCode.CommandRateExcessive) break;
                seq++;
                if (seq % 8 == 0) tick++;
            }
            Assert.That(last, Is.EqualTo(SimDiagnosticCode.CommandRateExcessive),
                        "the command budget must bound a flood inside the window");

            CommandValidationResult resend = validator.Accept(At(tick, seq), tick);
            Assert.That(resend.WasDuplicate, Is.True,
                        "a rate-rejected sequence stays marked, so a resend is a duplicate");
        }

        [Test]
        public void TheBudgetIsIntegerSoTheTrippingTickIsAFunctionOfTheInputsAlone()
        {
            var a = new CommandRateBudget(60, 8192, 4096);
            var b = new CommandRateBudget(60, 8192, 4096);
            for (int i = 0; i < 500; i++)
            {
                a.GrantTick();
                b.GrantTick();
                Assert.That(a.TrySpend(61), Is.EqualTo(b.TrySpend(61)));
                Assert.That(a.Credits, Is.EqualTo(b.Credits));
            }
            Assert.That(a.Credits, Is.LessThanOrEqualTo(a.CapacityCredits),
                        "an idle client accumulates nothing beyond its burst");
        }

        [Test]
        public void APartialSpendNeverHappens()
        {
            var budget = new CommandRateBudget(60, 60, 1);
            ulong before = budget.Credits;
            Assert.That(budget.TrySpend(1000), Is.False);
            Assert.That(budget.Credits, Is.EqualTo(before),
                        "a refused spend must cost nothing, or oversized packets drain the bucket");
        }
    }
}
