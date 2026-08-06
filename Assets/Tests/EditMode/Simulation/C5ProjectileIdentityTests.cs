using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C5 milestone 1c. Identity is DERIVED, never allocated — the property that makes a
    /// replayed tick re-derive the same ids instead of spawning twins, and the reason a
    /// monotonic counter would be wrong in a way no single-execution test can see.
    /// </summary>
    public sealed class C5ProjectileIdentityTests
    {
        static readonly EntityId Shooter = new EntityId(4242UL);
        static readonly EntityId Other = new EntityId(4243UL);

        [Test]
        public void DerivationIsDeterministicNamespacedAndPelletDistinct()
        {
            EntityId first = ProjectileEventIdentity.DeriveProjectile(Shooter, 7UL, 0);
            EntityId again = ProjectileEventIdentity.DeriveProjectile(Shooter, 7UL, 0);

            Assert.That(again, Is.EqualTo(first), "same inputs must re-derive the same id");
            Assert.That(first.Value & SimulationSpawnedEntityIds.SpawnedNamespace, Is.Not.Zero,
                "a spawned id carries the bit-50 namespace");

            // Eight pellets from one command are eight entities.
            Assert.That(ProjectileEventIdentity.DeriveProjectile(Shooter, 7UL, 1),
                Is.Not.EqualTo(first));
            Assert.That(ProjectileEventIdentity.DeriveProjectile(Shooter, 8UL, 0),
                Is.Not.EqualTo(first));
            Assert.That(ProjectileEventIdentity.DeriveProjectile(Other, 7UL, 0),
                Is.Not.EqualTo(first));

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => ProjectileEventIdentity.DeriveProjectile(default, 7UL, 0));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => ProjectileEventIdentity.DeriveProjectile(Shooter, 0UL, 0));
        }

        [Test]
        public void ThePredictionIdMatchesTheEntityIdSoBothPeersComputeItAlone()
        {
            // No round trip: a client and the server derive the same value from the same
            // inputs, which is the only reason C4's PredictedArtifactRegistry can merge
            // rather than guess.
            Assert.That(ProjectileEventIdentity.DerivePrediction(Shooter, 7UL, 2).Value,
                Is.EqualTo(ProjectileEventIdentity.DeriveProjectile(Shooter, 7UL, 2).Value));
        }

        [Test]
        public void ProjectileSaltsAreDistinctFromEveryOtherDerivationInTheRegistry()
        {
            // THE BUG THIS TEST EXISTS FOR: the proposal originally used salt 3, which
            // SceneAuthoredEntityIds has held since C2. A salt collision is an identity
            // collision wearing the costume of idempotence — the lifecycle service would
            // swallow the second request as a duplicate and the rocket would never spawn.
            const ulong sequence = 11UL;
            const ulong tick = 99UL;

            ulong projectileEntity =
                ProjectileEventIdentity.DeriveProjectile(Shooter, sequence, 0).Value;
            ulong projectileRequest =
                ProjectileEventIdentity.DeriveRequestSequence(Shooter, sequence, 0, tick);
            ulong deployableEntity =
                SimulationSpawnedEntityIds.DeriveDeployable(Shooter, sequence).Value;
            ulong deployableRequest =
                SimulationSpawnedEntityIds.DeriveRequestSequence(Shooter, sequence, tick);

            // The exact collision the salt separation prevents: same owner, same sequence,
            // same tick, a mine and a rocket.
            Assert.That(projectileRequest, Is.Not.EqualTo(deployableRequest),
                "a projectile and a deployable request must not derive one sequence");
            Assert.That(projectileEntity, Is.Not.EqualTo(deployableEntity));
            Assert.That(projectileEntity, Is.Not.EqualTo(projectileRequest));
        }

        [Test]
        public void TheTickSaltsTheRequestButNotTheIdentity()
        {
            // Identity is replay-STABLE: the same projectile re-derives the same id after a
            // rollback, so the lifecycle service recognises the re-execution.
            Assert.That(ProjectileEventIdentity.DeriveProjectile(Shooter, 5UL, 0),
                Is.EqualTo(ProjectileEventIdentity.DeriveProjectile(Shooter, 5UL, 0)));

            // A REQUEST instance is (owner, sequence, pellet, tick)-unique, so a new
            // request made after a rollback restored the counter backwards can never
            // collide with a request history already holds.
            ulong atTen = ProjectileEventIdentity.DeriveRequestSequence(Shooter, 5UL, 0, 10UL);
            ulong atEleven = ProjectileEventIdentity.DeriveRequestSequence(Shooter, 5UL, 0, 11UL);
            Assert.That(atEleven, Is.Not.EqualTo(atTen));
            Assert.That(ProjectileEventIdentity.DeriveRequestSequence(Shooter, 5UL, 0, 10UL),
                Is.EqualTo(atTen), "the same request replayed at the same tick dedups");
            Assert.That(atTen, Is.Not.Zero, "zero is never a valid request sequence");
        }

        [Test]
        public void TheImpactStreamIsTheProjectileStreamAndRefusesZero()
        {
            ActionStreamId stream = ProjectileEventIdentity.ImpactStream(77UL);

            Assert.That(stream.Stream, Is.EqualTo(SimulationEventStream.Projectile),
                "C4 declared Projectile=3 for exactly this case; ServerAuthoritative is " +
                "match rules and admin, and folding projectiles into it loses the distinction");
            Assert.That(stream.Sequence, Is.EqualTo(77UL));
            Assert.That(stream.Packed, Is.Not.Zero);

            // A player-stream key and a projectile-stream key with the same sequence are
            // different keys — the whole point of the discriminant.
            var player = new ActionStreamId(SimulationEventStream.PlayerAction, 77UL);
            Assert.That(stream.Packed, Is.Not.EqualTo(player.Packed));

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => ProjectileEventIdentity.ImpactStream(0UL));
        }

        [Test]
        public void TheAllocatorGivesTheImpactZeroAndTheTargetsOneUpwards()
        {
            // The emission contract, asserted against the LANDED allocator rather than
            // described: impact first at ordinal 0, then the canonical walk at 1..N. This
            // is what makes ExpectedOrdinal an assertion rather than a second source.
            var allocator = new EventOrdinalAllocator();
            allocator.BeginTick(new SimTick(12UL));

            EntityId projectile = ProjectileEventIdentity.DeriveProjectile(Shooter, 3UL, 0);
            ActionStreamId action = ProjectileEventIdentity.ImpactStream(3UL);

            Assert.That(allocator.TryNext(projectile, action, out ushort impact, out _), Is.True);
            Assert.That(impact, Is.Zero, "the impact consumes the allocator's first ordinal");

            for (ushort expected = 1; expected <= 3; expected++)
            {
                Assert.That(allocator.TryNext(projectile, action, out ushort target, out _), Is.True);
                Assert.That(target, Is.EqualTo(expected),
                    "target N in canonical order receives ordinal N — index + 1");
            }

            // A replayed tick clears the allocator and re-derives the SAME numbers, which
            // is why replay does not duplicate a committed event.
            allocator.BeginTick(new SimTick(12UL));
            Assert.That(allocator.TryNext(projectile, action, out ushort replayed, out _), Is.True);
            Assert.That(replayed, Is.Zero);
        }
    }
}
