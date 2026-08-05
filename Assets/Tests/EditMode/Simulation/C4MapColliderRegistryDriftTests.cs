using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Manifest closure step 3, deliverable 3 — the DRIFT cross-check the step-2 record
    /// named as an open hole. Two build outputs describe the same map: the scene's
    /// <c>SimColliderAuthoring</c> stamps (which the bound registry reads) and the
    /// generated <c>MapColliderRevision</c> table (which manifest row 6101 hashes).
    /// Nothing but a hand-edit, a stale re-forge, or a changed query layer mask can make
    /// them disagree, and a session that hashes a map it is not simulating is precisely
    /// the desync the manifest exists to prevent — so a disagreement must be a NAMED
    /// bind failure.
    ///
    /// <para>These tests pin the guard, not the scene: the positive case is fed the
    /// generated table's own id set, so it stays true across re-forges instead of
    /// freezing today's 623 ids into a test.</para>
    /// </summary>
    [TestFixture]
    public sealed class C4MapColliderRegistryDriftTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _cleanup.Count; i++)
                if (_cleanup[i] != null)
                    Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
        }

        static List<uint> TableIds()
        {
            MapColliderRevisionEntry[] entries = MapColliderRevision.Entries();
            var ids = new List<uint>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
                ids.Add(entries[i].StableColliderId);
            return ids;
        }

        // ------------------------------------------------------------------ agreement

        [Test]
        public void TheGeneratedTablesOwnIdSetVerifies()
        {
            List<uint> ids = TableIds();
            Assert.That(ids.Count, Is.GreaterThan(0),
                "the generated revision table is empty; ForgeColliderIdentity never ran");
            Assert.DoesNotThrow(
                () => MapColliderRevisionGuard.VerifyStaticIdsOrThrow(ids));
        }

        // ------------------------------------------------------------------- drift

        [Test]
        public void AnIdHashedButNotBoundIsANamedFailure()
        {
            List<uint> ids = TableIds();
            ids.RemoveAt(0);

            var thrown = Assert.Throws<MapColliderRevisionDriftException>(
                () => MapColliderRevisionGuard.VerifyStaticIdsOrThrow(ids));
            Assert.That(thrown.Message, Does.Contain("1 id(s) hashed but not bound"));
            Assert.That(thrown.Message, Does.Contain("ForgeColliderIdentity"));
        }

        [Test]
        public void AnIdBoundButNotHashedIsANamedFailure()
        {
            List<uint> ids = TableIds();
            // In the FORGE-AUTHORED half (bit 31 clear): a bit-31 id would be rejected
            // by the partition rule first and never reach the set comparison.
            ids.Add(0x7EEDBEEFU);

            var thrown = Assert.Throws<MapColliderRevisionDriftException>(
                () => MapColliderRevisionGuard.VerifyStaticIdsOrThrow(ids));
            Assert.That(thrown.Message, Does.Contain("1 id(s) bound but not hashed"));
            Assert.That(thrown.Message, Does.Contain("2129510127"));
        }

        [Test]
        public void AWholesaleMismatchNamesBothDirectionsAndTruncates()
        {
            var ids = new List<uint>();
            for (uint i = 1; i <= 40; i++) ids.Add(0x7000_0000U + i);

            var thrown = Assert.Throws<MapColliderRevisionDriftException>(
                () => MapColliderRevisionGuard.VerifyStaticIdsOrThrow(ids));
            Assert.That(thrown.Message, Does.Contain("hashed but not bound"));
            Assert.That(thrown.Message, Does.Contain("40 id(s) bound but not hashed"));
            Assert.That(thrown.Message, Does.Contain("and 32 more"),
                "a 623-entry mismatch must not print 623 ids");
        }

        [Test]
        public void ZeroAndDuplicateIdsFailClosedByName()
        {
            var withZero = new List<uint> { 1U, 0U };
            Assert.That(
                Assert.Throws<MapColliderRevisionDriftException>(
                    () => MapColliderRevisionGuard.VerifyStaticIdsOrThrow(withZero)).Message,
                Does.Contain("id 0"));

            var duplicated = new List<uint> { 7U, 7U };
            Assert.That(
                Assert.Throws<MapColliderRevisionDriftException>(
                    () => MapColliderRevisionGuard.VerifyStaticIdsOrThrow(duplicated)).Message,
                Does.Contain("duplicate stable id 7"));
        }

        // ------------------------------------------------- the registry overload

        [Test]
        public void TheRegistryOverloadReadsStaticBindingsAndIgnoresDynamicOnes()
        {
            uint tableId = TableIds()[0];

            var statics = new GameObject("DriftStatic");
            statics.layer = 0;
            statics.AddComponent<BoxCollider>();
            statics.AddComponent<SimColliderAuthoring>()
                .Configure(tableId, 0UL, SimColliderClass.StaticLevel);
            _cleanup.Add(statics);

            var moving = new GameObject("DriftDynamic");
            moving.layer = 0;
            moving.AddComponent<BoxCollider>();
            moving.AddComponent<SimColliderAuthoring>()
                .Configure(0x0BADF00DU, 4242UL, SimColliderClass.ServerOnlyDynamic);
            _cleanup.Add(moving);

            SimColliderRegistry registry = SimColliderRegistry.Build(
                new[]
                {
                    statics.GetComponent<Collider>(),
                    moving.GetComponent<Collider>()
                },
                1U);
            Assert.That(registry.Count, Is.EqualTo(2));

            var thrown = Assert.Throws<MapColliderRevisionDriftException>(
                () => MapColliderRevisionGuard.VerifyOrThrow(registry));

            // The dynamic binding is invisible to 6101; only the one static id counts,
            // so the whole rest of the table reads as "hashed but not bound".
            Assert.That(thrown.Message, Does.Not.Contain("195948557"),
                "0x0BADF00D must not be reported as an unhashed static id");
            Assert.That(thrown.Message, Does.Contain("0 id(s) bound but not hashed"));
            Assert.That(thrown.Message,
                Does.Contain((MapColliderRevision.Entries().Length - 1) +
                             " id(s) hashed but not bound"));
        }
    }
}
