using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C5 milestone 5. The three properties that make a projectile survive a rollback:
    /// tick deadlines instead of wall clock, integer quantization instead of floats, and
    /// a codec whose size is a checkable constant.
    /// </summary>
    public sealed class C5ProjectileStateTests
    {
        static readonly EntityId Shooter = new EntityId(4242UL);

        static ProjectileState Launch(
            double lifetimeSeconds = 2d, ulong spawnTick = 100UL, ushort rate = 60) =>
            ProjectileState.FromLaunch(
                Shooter, 7UL, 0, 2001U,
                new SimVec3(1.5f, 2.25f, -3f),
                new SimVec3(80f, 0f, 0f),
                new SimTick(spawnTick), lifetimeSeconds, rate);

        [Test]
        public void ExpiryIsAnAbsoluteTickConvertedOnceRoundingHalfAwayFromZero()
        {
            // 2.0 s at 60 Hz is 120 ticks, and the tick it expires ON is spawn + 120 —
            // not "120 ticks of accumulated deltaTime", which is what two peers at
            // different frame rates would disagree about.
            Assert.That(Launch(2d, 100UL).ExpiryTick, Is.EqualTo(220UL));

            // Half away from zero, not truncation and not banker's rounding: 0.125 s is
            // 7.5 ticks and a human reading the content asset predicts 8. Truncation
            // would say 7, and banker's rounding would say 8 here but 6 at 6.5 — the
            // pair below is what tells the three rules apart.
            Assert.That(Launch(0.125d, 0UL).ExpiryTick, Is.EqualTo(8UL));
            Assert.That(Launch(0.1083334d, 0UL).ExpiryTick, Is.EqualTo(7UL));   // 6.50 -> 7
            Assert.That(Launch(0.108d, 0UL).ExpiryTick, Is.EqualTo(6UL));       // 6.48 -> 6

            // A positive lifetime is never zero ticks — a fuse that rounds to nothing
            // would detonate on the tick it was fired.
            Assert.That(Launch(0.001d, 0UL).ExpiryTick, Is.EqualTo(1UL));

            // Zero means "no timeout" and is a real state, not a missing value.
            Assert.That(Launch(0d, 100UL).ExpiryTick, Is.EqualTo(0UL));
            Assert.That(Launch(0d, 100UL).HasExpired(new SimTick(ulong.MaxValue)), Is.False);

            Assert.That(Launch(2d, 100UL).HasExpired(new SimTick(219UL)), Is.False);
            Assert.That(Launch(2d, 100UL).HasExpired(new SimTick(220UL)), Is.True);

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => Launch(2d, 100UL, 0));
        }

        [Test]
        public void TheConversionHappensOnceSoTwoSpawnTicksShiftTheDeadlineNotItsLength()
        {
            // The defect this guards: recomputing LaunchTick + Seconds*Rate every tick
            // reintroduces float drift and makes one authored fuse fire at 119 or 121
            // depending on when it was fired.
            ProjectileState early = Launch(2d, 100UL);
            ProjectileState late = Launch(2d, 100_000UL);
            Assert.That(early.ExpiryTick - early.SpawnTick,
                Is.EqualTo(late.ExpiryTick - late.SpawnTick));
        }

        [Test]
        public void PositionAndVelocityAreIntegerMillimetres()
        {
            ProjectileState state = Launch();
            Assert.That(state.PositionXMillimetres, Is.EqualTo(1500));
            Assert.That(state.PositionYMillimetres, Is.EqualTo(2250));
            Assert.That(state.PositionZMillimetres, Is.EqualTo(-3000));
            Assert.That(state.VelocityXMillimetresPerSecond, Is.EqualTo(80000));

            // Half away from zero in BOTH directions — a rounding rule that is not
            // symmetric puts a systematic bias into every negative coordinate.
            Assert.That(ProjectileState.ToMillimetres(0.0015f), Is.EqualTo(2));
            Assert.That(ProjectileState.ToMillimetres(-0.0015f), Is.EqualTo(-2));
        }

        [Test]
        public void IntegrationIsIntegerAndReproducible()
        {
            ProjectileState a = Launch(2d, 0UL);
            ProjectileState b = a;
            for (int i = 0; i < 120; i++)
            {
                a.Integrate(20d, 1d / 60d);
                b.Integrate(20d, 1d / 60d);
            }

            Assert.That(b.PositionXMillimetres, Is.EqualTo(a.PositionXMillimetres));
            Assert.That(b.PositionYMillimetres, Is.EqualTo(a.PositionYMillimetres));
            Assert.That(b.VelocityYMillimetresPerSecond,
                Is.EqualTo(a.VelocityYMillimetresPerSecond));

            // THE QUANTIZATION IS VISIBLE HERE AND IS THE POINT. A float integrator
            // reaches -40.000 m/s after two seconds of 20 m/s². This one applies
            // round(20 × 1/60 × 1000) = 333 mm/s per tick, so 120 ticks give -39.960 m/s:
            // 0.1 % shallower, and IDENTICAL on every peer. That trade — a bounded,
            // declared quantization error instead of an unbounded, undeclared float
            // divergence — is the whole reason the state is integers.
            Assert.That(a.VelocityYMillimetresPerSecond, Is.EqualTo(-39960));
            Assert.That(a.PositionYMillimetres, Is.LessThan(2250));

            // Forward travel: round(80000/60) = 1333 mm per tick × 120 = 159.960 m from
            // x = 1.5 m, against a float integrator's 160.000 m. Four centimetres over
            // two seconds of flight, and it is the same four centimetres on both peers.
            Assert.That(a.PositionXMillimetres, Is.EqualTo(1500 + 159960));

            Assert.Throws<System.ArgumentOutOfRangeException>(() => a.Integrate(20d, 0d));
        }

        [Test]
        public void ValidateNamesEveryRefusal()
        {
            Assert.That(Launch().Validate().IsValid, Is.True);

            var zeroShooter = Launch();
            zeroShooter.ShooterEntity = 0UL;
            Assert.That(zeroShooter.Validate().Code, Is.EqualTo("projectile.zero_shooter"));

            var zeroSequence = Launch();
            zeroSequence.LaunchSequence = 0UL;
            Assert.That(zeroSequence.Validate().Code,
                Is.EqualTo("projectile.zero_launch_sequence"));

            var zeroContent = Launch();
            zeroContent.WeaponContentId = 0U;
            Assert.That(zeroContent.Validate().Code,
                Is.EqualTo("projectile.zero_weapon_content"));

            var backwards = Launch();
            backwards.ExpiryTick = backwards.SpawnTick - 1UL;
            Assert.That(backwards.Validate().Code,
                Is.EqualTo("projectile.expiry_before_spawn"));
        }

        [Test]
        public void CodecRoundTripsAtItsDeclaredLiteralSize()
        {
            // The size is a LITERAL because the R19 packed-size cross-check is shell
            // arithmetic that aborts on an expression — a gate that cannot run is not a
            // gate that passed (R23bis §3).
            Assert.That(ProjectileStateCodec.ByteSize, Is.EqualTo(65));

            ProjectileState original = Launch();
            original.ImpactResolved = true;
            byte[] bytes = ProjectileStateCodec.Serialize(original);
            Assert.That(bytes.Length, Is.EqualTo(65));

            ProjectileState decoded = ProjectileStateCodec.Deserialize(bytes);
            Assert.That(decoded.ShooterEntity, Is.EqualTo(original.ShooterEntity));
            Assert.That(decoded.LaunchSequence, Is.EqualTo(original.LaunchSequence));
            Assert.That(decoded.PelletIndex, Is.EqualTo(original.PelletIndex));
            Assert.That(decoded.WeaponContentId, Is.EqualTo(original.WeaponContentId));
            Assert.That(decoded.PositionZMillimetres, Is.EqualTo(original.PositionZMillimetres));
            Assert.That(decoded.VelocityXMillimetresPerSecond,
                Is.EqualTo(original.VelocityXMillimetresPerSecond));
            Assert.That(decoded.SpawnTick, Is.EqualTo(original.SpawnTick));
            Assert.That(decoded.ExpiryTick, Is.EqualTo(original.ExpiryTick));
            Assert.That(decoded.ImpactResolved, Is.True);

            var shortPayload = new byte[64];
            Assert.Throws<System.ArgumentException>(
                () => ProjectileStateCodec.Deserialize(shortPayload));
        }

        [Test]
        public void TheExactHashSeesTheImpactLatchAndTheDiagnosticHashDoesNot()
        {
            ProjectileState resolved = Launch();
            resolved.ImpactResolved = true;

            Assert.That(ExactHash(resolved), Is.Not.EqualTo(ExactHash(Launch())),
                "the impact latch is exact-hash state: a replay must not double-resolve");
            Assert.That(Diagnostic(resolved), Is.EqualTo(Diagnostic(Launch())),
                "the diagnostic hash answers 'same world', and a latch is not a position");

            // Velocity is likewise exact-only: a one-tick-stale comparison must not read
            // as a divergence because two peers sampled it a tick apart.
            ProjectileState moved = Launch();
            moved.VelocityXMillimetresPerSecond += 1;
            Assert.That(ExactHash(moved), Is.Not.EqualTo(ExactHash(Launch())));
            Assert.That(Diagnostic(moved), Is.EqualTo(Diagnostic(Launch())));
        }

        static ulong ExactHash(in ProjectileState state)
        {
            var builder = new StateHashBuilder();
            state.AppendExact(ref builder);
            return builder.Value;
        }

        static ulong Diagnostic(in ProjectileState state)
        {
            var builder = new StateHashBuilder();
            state.AppendDiagnostic(ref builder);
            return builder.Value;
        }
    }
}
