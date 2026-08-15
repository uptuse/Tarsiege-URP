using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Manifest closure step 2: PERMANENT COLLIDER IDENTITY and manifest row 6101.
    ///
    /// Pins the four properties the row is worth having: identity is DERIVED and
    /// stable across rebuilds, the encoding is deterministic, a moved collider moves
    /// the hash, and every gap — missing authoring, a doubled collider, an empty or
    /// mis-ordered revision — fails closed by name instead of producing a plausible
    /// map. No hash produced here is bound anywhere.
    /// </summary>
    [TestFixture]
    public sealed class C4MapColliderRevisionTests
    {
static MapColliderRevisionEntry Entry(uint id, int x = 0, byte kind = 1)
        {
            return new MapColliderRevisionEntry(
                id, kind, 0, true, true, false, false, false,
                10000, 0U, 0U, 0,
                new MapColliderShapeData(
                    MapColliderShapeKind.Box, 0, 0, 0,
                    1000, 1000, 1000, 0, 0, 0, false, 0, default),
                default,
                x, 0, 0,
                0, 0, 0, MapColliderIdentity.RotationScale,
                MapColliderIdentity.PositionScale,
                MapColliderIdentity.PositionScale,
                MapColliderIdentity.PositionScale);
        }

        // ------------------------------------------------------- the forged artifact

        [Test]
        public void TheForgedRevisionIsPresentSortedAndStatic()
        {
            MapColliderRevisionEntry[] entries = MapColliderRevision.Entries();
            Assert.That(MapColliderRevision.SourceScene,
                Is.EqualTo("Assets/Scenes/TarsiegeSandbox.unity"));
            Assert.That(entries.Length, Is.GreaterThan(0));

            var seen = new HashSet<uint>();
            for (int i = 0; i < entries.Length; i++)
            {
                Assert.That(entries[i].StableColliderId, Is.Not.EqualTo(0U));
                Assert.That(seen.Add(entries[i].StableColliderId), Is.True,
                    $"duplicate stable collider id {entries[i].StableColliderId}");
                Assert.That(entries[i].ColliderClass,
                    Is.EqualTo((byte)SimColliderClass.StaticLevel),
                    "the map revision covers static level colliders only");
                if (i > 0)
                    Assert.That(entries[i].StableColliderId,
                        Is.GreaterThan(entries[i - 1].StableColliderId),
                        "entries must be strictly ascending by id");
            }
        }

        [Test]
        public void TheManifestCarriesTheMapRevisionRow()
        {
            SimulationContentManifest manifest = CanonicalManifestSource.Build();
            SimulationContentEntry found = default;
            bool present = false;
            foreach (SimulationContentEntry entry in manifest.Entries)
                if (entry.Id.Value == ContentManifestIds.MapRevisionId)
                {
                    found = entry;
                    present = true;
                }

            Assert.That(present, Is.True, "row 6101 is no longer optional");
            Assert.That(found.Kind, Is.EqualTo(SimulationContentKind.MapColliderRevision));
            Assert.That(found.SchemaVersion,
                Is.EqualTo(CanonicalManifestSource.MapColliderRevisionPayloadSchemaVersion));
            Assert.That(found.CanonicalPayload.Length, Is.GreaterThan(1),
                "the payload must carry real entries, not just a tag");
        }

        // ------------------------------------------------------------- determinism

        [Test]
        public void EncodingIsDeterministic()
        {
            byte[] first = CanonicalManifestSource.EncodeMapColliderRevision(
                MapColliderRevision.Entries());
            byte[] second = CanonicalManifestSource.EncodeMapColliderRevision(
                MapColliderRevision.Entries());
            Assert.That(second, Is.EqualTo(first),
                "a second table read must encode to the same bytes");
        }

        [Test]
        public void IdsAreDerivedFromTheSceneKeyAndStableAcrossRebuilds()
        {
            // The forge re-derives ids from the hierarchy on every rebuild; the id is
            // a pure function of the key, so a rebuild that produces the same scene
            // structure produces the same ids. (The artifact-level proof is a second
            // forge run yielding a byte-identical asset; this pins the function.)
            const string key = "/AlphaBase#0/Alpha Bunker#0/Panel#3";
            uint once = MapColliderIdentity.StableId(key);
            uint twice = MapColliderIdentity.StableId(new string(key.ToCharArray()));
            Assert.That(twice, Is.EqualTo(once));
            Assert.That(once, Is.Not.EqualTo(0U));
            Assert.That(MapColliderIdentity.StableId(key + "x"), Is.Not.EqualTo(once),
                "a different scene key must not collide by construction");
            Assert.Throws<ArgumentException>(() => MapColliderIdentity.StableId(""));
        }

        [Test]
        public void RotationSignIsCanonicalized()
        {
            var go = new GameObject("rot");
            go.AddComponent<BoxCollider>();
            try
            {
                go.transform.rotation = new Quaternion(0.5f, 0.5f, 0.5f, 0.5f);
                MapColliderRevisionEntry positive =
                    MapColliderIdentity.CaptureStaticLevel(go.GetComponent<Collider>(), 7U);
                go.transform.rotation = new Quaternion(-0.5f, -0.5f, -0.5f, -0.5f);
                MapColliderRevisionEntry negative =
                    MapColliderIdentity.CaptureStaticLevel(go.GetComponent<Collider>(), 7U);
                Assert.That(negative.RotationWMicro, Is.EqualTo(positive.RotationWMicro),
                    "q and -q are the same rotation and must not hash apart");
                Assert.That(negative.RotationXMicro, Is.EqualTo(positive.RotationXMicro));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------ sensitivity

        [Test]
        public void AMovedColliderMovesTheEncoding()
        {
            var go = new GameObject("moved");
            try
            {
                go.AddComponent<BoxCollider>();
                go.transform.position = new Vector3(10f, 2f, -3f);
                var before = new[] { MapColliderIdentity.CaptureStaticLevel(go.GetComponent<Collider>(), 9U) };

                // One millimetre — the quantum itself, the smallest real map edit.
                go.transform.position = new Vector3(10.001f, 2f, -3f);
                var after = new[] { MapColliderIdentity.CaptureStaticLevel(go.GetComponent<Collider>(), 9U) };

                Assert.That(
                    CanonicalManifestSource.EncodeMapColliderRevision(after),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeMapColliderRevision(before)),
                    "moving a map collider must move the map revision hash");

                go.transform.rotation = Quaternion.Euler(0f, 1f, 0f);
                var rotated = new[] { MapColliderIdentity.CaptureStaticLevel(go.GetComponent<Collider>(), 9U) };
                Assert.That(
                    CanonicalManifestSource.EncodeMapColliderRevision(rotated),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeMapColliderRevision(after)));

                go.transform.localScale = new Vector3(2f, 1f, 1f);
                var scaled = new[] { MapColliderIdentity.CaptureStaticLevel(go.GetComponent<Collider>(), 9U) };
                Assert.That(
                    CanonicalManifestSource.EncodeMapColliderRevision(scaled),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeMapColliderRevision(rotated)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AddingOrRenamingAColliderMovesTheEncoding()
        {
            var one = new[] { Entry(100U) };
            var two = new[] { Entry(100U), Entry(200U) };
            Assert.That(
                CanonicalManifestSource.EncodeMapColliderRevision(two),
                Is.Not.EqualTo(CanonicalManifestSource.EncodeMapColliderRevision(one)));

            var renamed = new[] { Entry(101U) };
            Assert.That(
                CanonicalManifestSource.EncodeMapColliderRevision(renamed),
                Is.Not.EqualTo(CanonicalManifestSource.EncodeMapColliderRevision(one)),
                "the id set is part of the revision, not just the transforms");
        }

        // ------------------------------------------------------------ fail-closed

        [Test]
        public void TheEncoderFailsClosedOnEveryIdentityGap()
        {
            Assert.Throws<ArgumentNullException>(
                () => CanonicalManifestSource.EncodeMapColliderRevision(null));
            Assert.Throws<InvalidOperationException>(
                () => CanonicalManifestSource.EncodeMapColliderRevision(
                    Array.Empty<MapColliderRevisionEntry>()),
                "an empty revision may not hash as a valid map");
            Assert.Throws<InvalidOperationException>(
                () => CanonicalManifestSource.EncodeMapColliderRevision(
                    new[] { Entry(0U) }),
                "a zero id is missing identity, not identity zero");
            Assert.Throws<InvalidOperationException>(
                () => CanonicalManifestSource.EncodeMapColliderRevision(
                    new[] { Entry(5U), Entry(5U) }),
                "duplicate ids must fail closed");
            Assert.Throws<InvalidOperationException>(
                () => CanonicalManifestSource.EncodeMapColliderRevision(
                    new[] { Entry(9U), Entry(5U) }),
                "unsorted entries would make the hash order-dependent");

            Assert.Throws<InvalidOperationException>(
                () => CanonicalManifestSource.EncodeMapColliderRevision(
                    new[] { Entry(5U, 0, 99) }),
                "an undefined collider class must fail closed");
        }

        [Test]
        public void AuthoringFailsClosedOnATwoColliderObject()
        {
            var go = new GameObject("doubled");
            try
            {
                go.AddComponent<BoxCollider>();
                go.AddComponent<SphereCollider>();
                Assert.Throws<InvalidOperationException>(
                    () => MapColliderIdentity.AuthorStaticLevel(go, 42U),
                    "one stable id cannot address two shapes");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AuthoringStampsARegistrableStaticBinding()
        {
            var go = new GameObject("authored") { layer = GameLayers.BaseObject };
            try
            {
                var collider = go.AddComponent<BoxCollider>();
                MapColliderRevisionEntry entry =
                    MapColliderIdentity.AuthorStaticLevel(go, 4242U);
                Assert.That(entry.StableColliderId, Is.EqualTo(4242U));

                // The point of the stamp: the fail-closed registry now accepts it.
                SimColliderRegistry registry = SimColliderRegistry.Build(
                    new[] { collider }, 1u << GameLayers.BaseObject);
                Assert.That(registry.Count, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AnUnstampedColliderStillFailsTheRegistry()
        {
            var go = new GameObject("unstamped") { layer = GameLayers.BaseObject };
            try
            {
                var collider = go.AddComponent<BoxCollider>();
                Assert.Throws<SimColliderRegistryException>(
                    () => SimColliderRegistry.Build(
                        new[] { collider }, 1u << GameLayers.BaseObject),
                    "missing identity is a scene-registration failure, never a guess");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
