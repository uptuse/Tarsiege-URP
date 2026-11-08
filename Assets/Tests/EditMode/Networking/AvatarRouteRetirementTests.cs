using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// The blast-radius half of the D-8 exhaustion outage.
    ///
    /// <para>When <c>SimulationHostBootstrap.RegisterAvatar</c> threw partway — which is
    /// what a refused D-8 begin did to a joining player — Netcode swallowed the exception
    /// and the avatar stayed on the wire with no command route. Its first input packet then
    /// reached <c>PlayerAvatarCommandApplier.ApplyCommand</c>, which classified it as
    /// "the transport named someone who does not exist", threw, and latched the simulation
    /// host fatal FOR EVERY PLAYER IN THE MATCH. One client's failed spawn, everybody's
    /// server.</para>
    ///
    /// <para>The classification was the defect. A spawn the server itself refused is an
    /// identity the server KNOWS and has deliberately left routeless — the same shape as a
    /// player who left, which this class has always dropped-and-counted. These tests pin
    /// that third case; they exercise API introduced by the fix and so, unlike the two
    /// sibling fixtures, they are new coverage rather than a pre-fix red.</para>
    /// </summary>
    [TestFixture]
    public sealed class AvatarRouteRetirementTests
    {
        [Test]
        public void ACommandForARetiredIdentityIsDroppedAndCountedNotFatal()
        {
            var applier = new PlayerAvatarCommandApplier();
            var entity = new EntityId(106);

            applier.RetireEntity(entity);
            applier.ApplyCommand(Command(entity, sequence: 1));

            Assert.That(applier.RetiredCommandCount, Is.EqualTo(1L),
                "a refused spawn's command is a counted drop");
            Assert.That(applier.UnroutedCommandCount, Is.Zero,
                "and specifically NOT the fail-closed 'never existed' case");
        }

        /// <summary>
        /// The fail-closed case is untouched: an identity nobody ever named still throws.
        /// Retirement is a statement about a specific id, not a global softening.
        /// </summary>
        [Test]
        public void ACommandForATrulyUnknownIdentityStillThrows()
        {
            var applier = new PlayerAvatarCommandApplier();
            applier.RetireEntity(new EntityId(106));

            Assert.Throws<System.InvalidOperationException>(
                () => applier.ApplyCommand(Command(new EntityId(999), sequence: 1)));
            Assert.That(applier.UnroutedCommandCount, Is.EqualTo(1L));
        }

        /// <summary>
        /// A zero id is not an identity and cannot be retired — retiring it would put the
        /// "no attributable entity" sentinel into the drop list and quietly swallow every
        /// malformed command that carries it.
        /// </summary>
        [Test]
        public void TheZeroIdentityCannotBeRetired()
        {
            var applier = new PlayerAvatarCommandApplier();
            applier.RetireEntity(default);

            Assert.Throws<System.InvalidOperationException>(
                () => applier.ApplyCommand(Command(default, sequence: 1)));
        }

        static SimPlayerCommand Command(EntityId entity, ushort sequence) =>
            new SimPlayerCommand(
                entity,
                tick: 1u,
                sequence: sequence,
                moveX: 0f,
                moveY: 0f,
                yawDegrees: 0f,
                pitchDegrees: 0f,
                spaceHeld: false,
                skiHeld: false,
                fireHeld: false,
                packHeld: false,
                grenadeHeld: false,
                mineHeld: false,
                interactHeld: false,
                weaponSlot: 0);
    }
}
