using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

// Unity 6 ships its own UnityEngine.EntityId; the simulation's is the one meant here.
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-8 CAPACITY AT 64 PLAYERS — the arithmetic, executed rather than argued.
    ///
    /// <para>Reclaim made the ordering table survive a long match: a completed generation's
    /// slot comes back, so identities may pass through it forever. It did not make the table
    /// big enough. Capacity bounds CONCURRENTLY-LIVE identities, and the shipping composition
    /// sized it at <c>CommittedEventProtocol.MaxLifecycleJournalEntries</c> — 2048 — which is
    /// the very same constant <c>SandboxSimulationSessionInstaller</c> hands the lifecycle
    /// BACKEND for its own instance array. So the guard was asked to hold one slot for every
    /// pooled instance the backend can hold, plus one for every avatar, plus one for every
    /// scene-authored health, out of a table exactly the size of the first term alone:</para>
    ///
    /// <code>
    ///   2048  pooled instances   PooledEntityLifecycleBackend._slots.Length (an exact ceiling)
    ///  +  64  avatars            never pooled — NGO player objects
    ///  +  31  scene healths      never pooled — measured in TarsiegeSandbox.unity
    ///  ----
    ///    2143  concurrently live      versus  2048 slots
    /// </code>
    ///
    /// <para>That fails closed, correctly — and a fail-closed refusal can land on a JOINING
    /// AVATAR, which is the death chain the D-8 lifecycle work already paid for once. It now
    /// needs a saturated server rather than a stopwatch to reach, which is worse, not better:
    /// it arrives at exactly the population the whole project exists to support.</para>
    /// </summary>
    [TestFixture]
    public sealed class LifecycleOrderingCapacityTests
    {
        // The verified worst case, each term traceable to a constant or a measurement.
        const int PoolCapacity = 2048;   // the backend's own slot array
        const int Avatars = 64;          // ADR-0004 / RelevanceSolver.PlayerCapacity
        const int SceneHealths = 31;     // measured in the shipping sandbox scene

        readonly List<GameObject> _spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        /// <summary>
        /// THE ONE THE LAUNCH NEEDED. The table the production composer actually builds must
        /// admit the whole worst-case live population.
        ///
        /// <para>Against the pre-fix sizing this goes red on the FIRST egress identity after
        /// the 2048th pooled instance, with <c>DespawnOrderingViolation</c> — and that
        /// identity is a player's avatar.</para>
        /// </summary>
        [Test]
        public void TheShippingTableAdmitsTheWorstCaseLivePopulation()
        {
            LifecycleOrderingPolicy policy = BuildShippingOrdering(out int backendCapacity);
            Assert.That(backendCapacity, Is.EqualTo(PoolCapacity),
                "the backend's tracked capacity is the term this table is sized against");

            for (int i = 1; i <= PoolCapacity; i++)
                Assert.That(
                    policy.TryBegin(new EntityId((ulong)i), LifecycleAdmission.Contended,
                        out SimDiagnosticCode pooled),
                    Is.True, $"pooled instance {i}/{PoolCapacity} was refused with {pooled}");

            for (int i = 0; i < Avatars + SceneHealths; i++)
                Assert.That(
                    policy.TryBegin(new EntityId((ulong)(PoolCapacity + 1 + i)),
                        LifecycleAdmission.Reserved, out SimDiagnosticCode egress),
                    Is.True,
                    $"egress identity {i + 1}/{Avatars + SceneHealths} was refused with " +
                    $"{egress} once {PoolCapacity} pooled instances were live — a saturated " +
                    "server would refuse a joining player's avatar");

            Assert.That(policy.LiveCount,
                Is.EqualTo(PoolCapacity + Avatars + SceneHealths));
        }

        /// <summary>
        /// The guarantee stated the way it will be believed: no amount of pooled content can
        /// be the reason a player cannot join.
        /// </summary>
        [Test]
        public void ASaturatedPooledPopulationNeverRefusesAJoiningAvatar()
        {
            LifecycleOrderingPolicy policy = BuildShippingOrdering(out _);

            int admitted = 0;
            for (int i = 1; i <= policy.Capacity * 2; i++)
                if (policy.TryBegin(new EntityId((ulong)i), LifecycleAdmission.Contended, out _))
                    admitted++;

            Assert.That(admitted, Is.EqualTo(policy.Capacity - policy.ReservedCapacity),
                "contended callers must fill exactly the unreserved share and stop");
            Assert.That(policy.ContendedRefusalCount, Is.GreaterThan(0L),
                "the reserve did nothing: no contended allocation was ever turned away");

            Assert.That(
                policy.TryBegin(new EntityId(90000001UL), LifecycleAdmission.Reserved,
                    out SimDiagnosticCode code),
                Is.True,
                $"a joining avatar was refused with {code} while only pooled content held " +
                "the table — the reserve exists precisely so this cannot happen");
        }

        /// <summary>
        /// The reserve is a floor, not a suggestion, and a genuinely full table still fails
        /// closed rather than evicting a live generation to make room.
        /// </summary>
        [Test]
        public void TheReserveIsWithheldFromContendedCallersAndStillFailsClosedWhenFull()
        {
            var policy = new LifecycleOrderingPolicy(100, 20);

            int contended = 0;
            for (int i = 1; i <= 200; i++)
                if (policy.TryBegin(new EntityId((ulong)i), LifecycleAdmission.Contended, out _))
                    contended++;
            Assert.That(contended, Is.EqualTo(80), "contended share is capacity minus reserve");

            for (int i = 0; i < 20; i++)
                Assert.That(
                    policy.TryBegin(new EntityId((ulong)(500000 + i)),
                        LifecycleAdmission.Reserved, out _),
                    Is.True, $"reserved identity {i + 1}/20 was refused inside its own reserve");

            Assert.That(policy.LiveCount, Is.EqualTo(100));
            Assert.That(
                policy.TryBegin(new EntityId(999999UL), LifecycleAdmission.Reserved,
                    out SimDiagnosticCode full),
                Is.False, "a table of 100 LIVE generations must fail closed on the 101st");
            Assert.That(full, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        /// <summary>
        /// A reserve that swallowed the whole table would refuse the pooled content a session
        /// is mostly made of, from the first shot fired. Caught at construction.
        /// </summary>
        [Test]
        public void AReserveThatLeavesNoContendedCapacityIsRefusedAtConstruction()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new LifecycleOrderingPolicy(64, 64));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new LifecycleOrderingPolicy(64, 65));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new LifecycleOrderingPolicy(64, -1));
        }

        /// <summary>
        /// Admission is consulted only on ALLOCATION. An identity that already holds a slot
        /// can never be refused for want of one, however contended the table is — otherwise
        /// a projectile mid-flight could lose its own ordering under pressure.
        /// </summary>
        [Test]
        public void AnIdentityThatAlreadyHoldsASlotIsNeverRefusedByAdmission()
        {
            var policy = new LifecycleOrderingPolicy(4, 2);
            var mine = new EntityId(1);

            Assert.That(policy.TryBegin(mine, LifecycleAdmission.Contended, out _), Is.True);
            Assert.That(policy.TryBegin(new EntityId(2), LifecycleAdmission.Contended, out _),
                Is.True, "the second of two contended slots");
            Assert.That(policy.TryBegin(new EntityId(3), LifecycleAdmission.Contended, out _),
                Is.False, "the contended share is spent");

            Assert.That(policy.TryBegin(mine, LifecycleAdmission.Contended, out _), Is.True,
                "re-registering an identity that already holds a live slot is idempotent " +
                "and allocates nothing, so the contended ceiling does not apply to it");
        }

        /// <summary>
        /// PRODUCTION SIZING, not a number retyped into a test. The composer derives the
        /// table from the backend it is handed, so a pool resize carries the ordering table
        /// with it and the two can no longer drift into the state that caused this bug.
        /// </summary>
        [Test]
        public void TheComposerSizesTheTableFromTheBackendItIsGiven()
        {
            LifecycleOrderingPolicy small = BuildOrderingFor(64, out _);
            Assert.That(small.Capacity,
                Is.EqualTo(64 + LifecycleOrderingPolicy.ReservedIdentityCapacity));
            Assert.That(small.ReservedCapacity,
                Is.EqualTo(LifecycleOrderingPolicy.ReservedIdentityCapacity));

            LifecycleOrderingPolicy shipping = BuildShippingOrdering(out _);
            Assert.That(shipping.Capacity,
                Is.EqualTo(PoolCapacity + LifecycleOrderingPolicy.ReservedIdentityCapacity),
                "the shipping table is the backend's own instance ceiling plus the reserve");
        }

        /// <summary>
        /// The reserve has to cover every identity that binds through the damage egress at
        /// once: 64 avatars and the scene-authored healths. Stated as a test so that growing
        /// the map past the headroom fails here rather than on a live server.
        /// </summary>
        [Test]
        public void TheReserveCoversEveryEgressClassIdentityWithHeadroom()
        {
            int required = Avatars + SceneHealths;
            Assert.That(LifecycleOrderingPolicy.ReservedIdentityCapacity,
                Is.GreaterThanOrEqualTo(required),
                $"the reserve must hold {Avatars} avatars and {SceneHealths} scene healths");
            Assert.That(
                LifecycleOrderingPolicy.ReservedIdentityCapacity - Avatars,
                Is.GreaterThanOrEqualTo(SceneHealths * 4),
                "the map is generator-emitted and growing; the reserve keeps room for " +
                "several times today's scene furniture before it is threatened");
        }

        // ------------------------------------------------------------------ composition

        /// <summary>
        /// The real production composer over a real backend. `Build` is the site the
        /// shipping scene reaches (`SandboxSimulationSessionInstaller` calls it), so the
        /// sizing under test is the sizing that ships.
        /// </summary>
        LifecycleOrderingPolicy BuildOrderingFor(int backendCapacity, out int trackedCapacity)
        {
            var prefab = new GameObject("lifecycle-capacity-content");
            _spawned.Add(prefab);

            var catalog = new Dictionary<uint, GameObject> { { 1U, prefab } };
            var backend = new PooledEntityLifecycleBackend(catalog, backendCapacity);
            trackedCapacity = backend.TrackedCapacity;

            SimulationSessionCapabilities capabilities = SessionCapabilitiesInstaller.Build(
                SimulationAuthority.Server,
                backend,
                new ServerAuthorityCueSink(),
                new SimTick(0UL));

            return (LifecycleOrderingPolicy)capabilities.LifecycleOrdering;
        }

        LifecycleOrderingPolicy BuildShippingOrdering(out int trackedCapacity) =>
            BuildOrderingFor(PoolCapacity, out trackedCapacity);
    }
}
