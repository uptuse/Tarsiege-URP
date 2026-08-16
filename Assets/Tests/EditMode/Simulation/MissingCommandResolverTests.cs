using System;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// §C16's missing-command policy: "held input may be repeated for a missing command only
    /// under an explicit bounded rule."
    ///
    /// <para>The safety property — no synthesized pressed edge — is discharged by D-1's
    /// REPRESENTATION rather than by a masking step in the resolver, so the tests assert the
    /// arithmetic rather than a flag: a repeated LEVEL yields
    /// <c>ButtonEdges.Pressed(x, x) == 0</c> by construction, and there is no code path here that
    /// could forget it.</para>
    /// </summary>
    public sealed class MissingCommandResolverTests
    {
        static readonly EntityId Owner = new EntityId(7);

        static SimPlayerCommand Held(uint tick, ushort sequence) =>
            new SimPlayerCommand(Owner, tick, sequence, 0.5f, -0.25f, 90f, 10f,
                spaceHeld: true, skiHeld: true, fireHeld: true,
                // v13: pack HELD and the other three released, so the hold arm has a
                // level to preserve and the zero arm has one to release.
                packHeld: true, grenadeHeld: false, mineHeld: false, interactHeld: false,
                weaponSlot: 2);

        /// <summary>
        /// The mask a <see cref="SimPlayerCommand"/>'s seven level bools correspond to. Built in
        /// the TEST rather than in production, because the resolver's job is to preserve levels
        /// and <see cref="ButtonEdges"/> is the assembly's statement of what levels imply — the
        /// two are deliberately separate, which is why the property cannot be faked by a helper
        /// both sides share.
        /// </summary>
        static CommandButton Mask(in SimPlayerCommand command) =>
            (command.SpaceHeld ? CommandButton.Jet : CommandButton.None) |
            (command.SkiHeld ? CommandButton.Ski : CommandButton.None) |
            (command.FireHeld ? CommandButton.Fire : CommandButton.None) |
            (command.PackHeld ? CommandButton.Pack : CommandButton.None) |
            (command.GrenadeHeld ? CommandButton.Grenade : CommandButton.None) |
            (command.MineHeld ? CommandButton.Mine : CommandButton.None) |
            (command.InteractHeld ? CommandButton.Interact : CommandButton.None);

        [Test]
        public void AnUndefinedPolicyIsRefused() =>
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new MissingCommandResolver((MissingCommandPolicy)77, 6));

        [Test]
        public void TheEnumValuesArePlainIntegersAndNeverRenumbered()
        {
            Assert.That((byte)MissingCommandPolicy.HoldLastInput, Is.EqualTo(1));
            Assert.That((byte)MissingCommandPolicy.ZeroInput, Is.EqualTo(2));
            Assert.That(Enum.GetValues(typeof(MissingCommandPolicy)).Length, Is.EqualTo(2),
                "a new arm is a protocol atom and needs its own version bump");
        }

        [Test]
        public void TheHoldArmRepeatsEveryLevelBitAndSynthesizesNoEdge()
        {
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);
            SimPlayerCommand real = Held(100, 55);
            resolver.Observe(real);

            SimPlayerCommand fill = resolver.ResolveMissing(
                Owner, 101, out SimDiagnosticCode code, out MissingCommandPolicy arm);

            Assert.That(code, Is.EqualTo(SimDiagnosticCode.CommandMissing));
            Assert.That(arm, Is.EqualTo(MissingCommandPolicy.HoldLastInput));
            Assert.That(fill.Tick, Is.EqualTo(101u), "the fill takes the CURRENT tick");
            Assert.That(fill.Sequence, Is.EqualTo(real.Sequence),
                "the fill keeps the ORIGINAL sequence — it is not a new command");
            Assert.That(fill.SpaceHeld, Is.True);
            Assert.That(fill.SkiHeld, Is.True);
            Assert.That(fill.FireHeld, Is.True);
            Assert.That(fill.WeaponSlot, Is.EqualTo(real.WeaponSlot),
                "the slot is an ABSOLUTE LEVEL; zeroing it would deselect the weapon for a tick");

            Assert.That(ButtonEdges.Pressed(Mask(fill), Mask(real)), Is.EqualTo(CommandButton.None),
                "§C16: a repeated level must not synthesize a pressed edge");
        }

        [Test]
        public void TheHoldIsBoundedAndThenFallsToNeutralWithOrientationPreserved()
        {
            const byte bound = 3;
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, bound);
            SimPlayerCommand real = Held(100, 55);
            resolver.Observe(real);

            for (int i = 1; i <= bound; i++)
            {
                SimPlayerCommand fill = resolver.ResolveMissing(
                    Owner, (uint)(100 + i), out _, out MissingCommandPolicy arm);
                Assert.That(arm, Is.EqualTo(MissingCommandPolicy.HoldLastInput), "hold " + i);
                Assert.That(fill.SpaceHeld, Is.True, "hold " + i);
                Assert.That(resolver.HeldTicks, Is.EqualTo((byte)i));
            }

            SimPlayerCommand beyond = resolver.ResolveMissing(
                Owner, 104, out _, out MissingCommandPolicy expired);

            Assert.That(expired, Is.EqualTo(MissingCommandPolicy.ZeroInput));
            Assert.That(beyond.SpaceHeld, Is.False);
            Assert.That(beyond.SkiHeld, Is.False);
            Assert.That(beyond.FireHeld, Is.False);
            Assert.That(beyond.MoveX, Is.Zero);
            Assert.That(beyond.MoveY, Is.Zero);
            Assert.That(beyond.YawDegrees, Is.EqualTo(real.YawDegrees),
                "zeroing yaw would snap the avatar's facing to due north on a dropped packet");
            Assert.That(beyond.PitchDegrees, Is.EqualTo(real.PitchDegrees));
            Assert.That(beyond.WeaponSlot, Is.EqualTo(real.WeaponSlot));
        }

        /// <summary>
        /// The RUN grows past the hold bound, which is the whole reason it is reported separately.
        /// Reporting the hold alone would truncate every observed distribution at
        /// <c>MaxHeldRepeatTicks</c> and make Q4's bound look self-confirming.
        /// </summary>
        [Test]
        public void TheRunLengthKeepsGrowingAfterTheHoldSaturates()
        {
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 2);
            resolver.Observe(Held(100, 55));

            for (int i = 1; i <= 10; i++)
                resolver.ResolveMissing(Owner, (uint)(100 + i), out _, out _);

            Assert.That(resolver.HeldTicks, Is.EqualTo((byte)2), "the hold saturates at its bound");
            Assert.That(resolver.RunLength, Is.EqualTo(10), "the run does not");

            resolver.Observe(Held(111, 56));
            Assert.That(resolver.RunLength, Is.Zero, "a real command ends the run");
            Assert.That(resolver.HeldTicks, Is.Zero);
        }

        [Test]
        public void TheZeroArmNeverHoldsEvenWithALargeBound()
        {
            var resolver = new MissingCommandResolver(MissingCommandPolicy.ZeroInput, 200);
            resolver.Observe(Held(100, 55));

            SimPlayerCommand fill = resolver.ResolveMissing(
                Owner, 101, out _, out MissingCommandPolicy arm);

            Assert.That(arm, Is.EqualTo(MissingCommandPolicy.ZeroInput));
            Assert.That(fill.FireHeld, Is.False);
        }

        [Test]
        public void AZeroBoundReducesHoldLastInputToZeroInput()
        {
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 0);
            resolver.Observe(Held(100, 55));
            resolver.ResolveMissing(Owner, 101, out _, out MissingCommandPolicy arm);
            Assert.That(arm, Is.EqualTo(MissingCommandPolicy.ZeroInput));
        }

        [Test]
        public void AnEntityWithNoAcceptedCommandIsServedNeutralAndStillCounted()
        {
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);
            SimPlayerCommand fill = resolver.ResolveMissing(
                Owner, 5, out SimDiagnosticCode code, out MissingCommandPolicy arm);

            Assert.That(code, Is.EqualTo(SimDiagnosticCode.CommandMissing),
                "'we have never heard from this client' is exactly the condition §C16 wants countable");
            Assert.That(arm, Is.EqualTo(MissingCommandPolicy.ZeroInput));
            Assert.That(fill.Sequence, Is.Zero);
            Assert.That(resolver.RunLength, Is.EqualTo(1));
        }

        // ────────────────────────────────────────────────────────────────────────────────────
        // C-D2-4 — THE FILL ENTERS NEITHER THE VALIDATOR NOR THE QUEUE.
        // ────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// HALF ONE, the originally mandated assertion. A fill carries the LAST ACCEPTED sequence,
        /// so offering it to the landed dedup register is refused as a duplicate WITH CERTAINTY —
        /// which is precisely the defect that killed D-1's timeout fabricator, reproduced here so
        /// nobody re-introduces it by "just enqueuing the fill".
        /// </summary>
        [Test]
        public void MissingCommandFill_IsNeverOfferedToTheValidator()
        {
            var validator = new PlayerCommandValidator(
                60, CommandAcceptanceWindow.Default, CommandAcceptanceLimits.Default);
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);

            var real = new PlayerCommand(100, 55, 0, 0, 0, 0, CommandButton.Jet, 1);
            Assert.That(validator.Accept(real, 100).Accepted, Is.True);
            resolver.Observe(new SimPlayerCommand(
                Owner, 100, 55, 0f, 0f, 0f, 0f, true, false, false,
                false, false, false, false, 1));

            SimPlayerCommand fill = resolver.ResolveMissing(Owner, 101, out _, out _);

            // What WOULD happen if a future edit re-routed the fill through ingress.
            var asWire = new PlayerCommand(
                fill.Tick, fill.Sequence, 0, 0, 0, 0, CommandButton.Jet, fill.WeaponSlot);
            CommandValidationResult result = validator.Accept(asWire, 101);

            Assert.That(result.Accepted, Is.False);
            Assert.That(result.WasDuplicate, Is.True);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.CommandDuplicate),
                "the outcome is CERTAIN, not merely likely — the shift register already holds " +
                "this sequence, so a validator-routed fill is a dead input path forever");
        }

        /// <summary>
        /// HALF TWO, added by condition C-D2-4. The original assertion covered the validator and
        /// left the QUEUE open: an implementation could have minted a
        /// <see cref="SimPlayerCommand"/> and enqueued it directly, which mints a sequence a
        /// trace reader cannot distinguish from a client's. It does not. The fill is produced at
        /// APPLY time and never reaches the ring.
        /// </summary>
        [Test]
        public void MissingCommandFill_IsNeverEnqueuedEither()
        {
            var queue = new SimCommandQueue(16);
            var resolver = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);
            resolver.Observe(new SimPlayerCommand(
                Owner, 100, 55, 0f, 0f, 0f, 0f, true, false, false,
                false, false, false, false, 1));

            int before = queue.Count;
            long appliedBefore = queue.AppliedCount;
            long duplicatesBefore = queue.DuplicateCount;

            for (int i = 1; i <= 5; i++)
                resolver.ResolveMissing(Owner, (uint)(100 + i), out _, out _);

            Assert.That(queue.Count, Is.EqualTo(before),
                "resolving a missing tick must not touch the ingress ring");
            Assert.That(queue.AppliedCount, Is.EqualTo(appliedBefore),
                "a fill that raised the queue's counters would mint a sequence a trace could not " +
                "tell from a client's");
            Assert.That(queue.DuplicateCount, Is.EqualTo(duplicatesBefore));
        }
    }
}
