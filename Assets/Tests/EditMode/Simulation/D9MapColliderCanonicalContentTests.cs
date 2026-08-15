using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// D9 row-6101 schema-2 closure: every collision input represented by the
    /// generated map row is deterministic, field-sensitive, and fail-closed.
    /// </summary>
    [TestFixture]
    public sealed class D9MapColliderCanonicalContentTests
    {
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _cleanup.Count - 1; i >= 0; i--)
                if (_cleanup[i] != null)
                    UnityEngine.Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
        }

        GameObject NewObject(string name, int layer = 0)
        {
            var go = new GameObject(name) { layer = layer };
            _cleanup.Add(go);
            return go;
        }

        T Keep<T>(T value) where T : UnityEngine.Object
        {
            _cleanup.Add(value);
            return value;
        }

        static byte[] Encode(Collider collider, uint id = 41U, string materialGuid = null) =>
            CanonicalManifestSource.EncodeMapColliderRevision(
                new[] { MapColliderIdentity.CaptureStaticLevel(collider, id, materialGuid) });

        static void Different(byte[] before, byte[] after, string field) =>
            Assert.That(after, Is.Not.EqualTo(before), field + " must move row 6101");

        static Mesh TetraMesh(string name = "tetra")
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                Vector3.zero, Vector3.right, Vector3.up, Vector3.forward,
            };
            mesh.triangles = new[]
            {
                0, 2, 1,
                0, 1, 3,
                0, 3, 2,
                1, 2, 3,
            };
            return mesh;
        }

        [Test]
        public void ForgedArtifactUsesSchema3AndEveryEntryHasExplicitShape()
        {
            Assert.That(CanonicalManifestSource.MapColliderRevisionPayloadSchemaVersion,
                Is.EqualTo(3));

            bool box = false;
            bool mesh = false;
            bool terrain = false;
            MapColliderRevisionEntry[] entries = MapColliderRevision.Entries();
            Assert.That(entries.Length, Is.GreaterThan(0));
            for (int i = 0; i < entries.Length; i++)
            {
                Assert.DoesNotThrow(entries[i].ValidateOrThrow);
                box |= entries[i].Shape.Kind == MapColliderShapeKind.Box;
                mesh |= entries[i].Shape.Kind == MapColliderShapeKind.Mesh;
                terrain |= entries[i].Shape.Kind == MapColliderShapeKind.Terrain;
                Assert.That(entries[i].GameplayLayer, Is.InRange(0, 31));
                if (entries[i].Shape.Kind == MapColliderShapeKind.Mesh ||
                    entries[i].Shape.Kind == MapColliderShapeKind.Terrain)
                    Assert.That(entries[i].Shape.GeometryDigest,
                        Is.Not.EqualTo(default(ContentHash256)));
            }
            Assert.That(box && mesh && terrain, Is.True,
                "the shipping table must explicitly represent all live map shape kinds");

            SimulationContentManifest manifest = CanonicalManifestSource.Build();
            SimulationContentEntry row = default;
            bool found = false;
            foreach (SimulationContentEntry entry in manifest.Entries)
                if (entry.Id.Value == ContentManifestIds.MapRevisionId)
                {
                    row = entry;
                    found = true;
                    break;
                }
            Assert.That(found, Is.True);
            Assert.That(row.SchemaVersion,
                Is.EqualTo(CanonicalManifestSource.MapColliderRevisionPayloadSchemaVersion));
        }

        [Test]
        public void BoxCenterAndSizeAreFieldSensitive()
        {
            GameObject go = NewObject("box");
            BoxCollider box = go.AddComponent<BoxCollider>();
            byte[] baseline = Encode(box);

            box.center = new Vector3(0.001f, 0f, 0f);
            Different(baseline, Encode(box), "BoxCollider.center");
            box.center = Vector3.zero;

            box.size = new Vector3(1.001f, 1f, 1f);
            Different(baseline, Encode(box), "BoxCollider.size");
        }

        [Test]
        public void SphereCenterAndRadiusAreFieldSensitive()
        {
            GameObject go = NewObject("sphere");
            SphereCollider sphere = go.AddComponent<SphereCollider>();
            byte[] baseline = Encode(sphere);

            sphere.center = new Vector3(0f, 0.001f, 0f);
            Different(baseline, Encode(sphere), "SphereCollider.center");
            sphere.center = Vector3.zero;

            sphere.radius += 0.001f;
            Different(baseline, Encode(sphere), "SphereCollider.radius");
        }

        [Test]
        public void CapsuleCenterRadiusHeightAndDirectionAreFieldSensitive()
        {
            GameObject go = NewObject("capsule");
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            byte[] baseline = Encode(capsule);

            capsule.center = new Vector3(0f, 0f, 0.001f);
            Different(baseline, Encode(capsule), "CapsuleCollider.center");
            capsule.center = Vector3.zero;

            capsule.radius += 0.001f;
            Different(baseline, Encode(capsule), "CapsuleCollider.radius");
            capsule.radius -= 0.001f;

            capsule.height += 0.001f;
            Different(baseline, Encode(capsule), "CapsuleCollider.height");
            capsule.height -= 0.001f;

            capsule.direction = capsule.direction == 1 ? 2 : 1;
            Different(baseline, Encode(capsule), "CapsuleCollider.direction");
        }

        [Test]
        public void GenericColliderAndGameplayLayerFieldsAreSensitive()
        {
            GameObject go = NewObject("generic");
            BoxCollider box = go.AddComponent<BoxCollider>();
            byte[] baseline = Encode(box);

            go.layer = GameLayers.Terrain;
            Different(baseline, Encode(box), "gameplay layer");
            go.layer = 0;

            box.isTrigger = true;
            Different(baseline, Encode(box), "isTrigger");
            box.isTrigger = false;

            box.enabled = false;
            Different(baseline, Encode(box), "enabled");
            box.enabled = true;

            box.contactOffset = 0.011f;
            Different(baseline, Encode(box), "contactOffset");
            box.contactOffset = Physics.defaultContactOffset;

            box.includeLayers = 1 << GameLayers.Vehicle;
            Different(baseline, Encode(box), "includeLayers");
            box.includeLayers = 0;

            box.excludeLayers = 1 << GameLayers.Player;
            Different(baseline, Encode(box), "excludeLayers");
            box.excludeLayers = 0;

            box.layerOverridePriority = 1;
            Different(baseline, Encode(box), "layerOverridePriority");
            box.layerOverridePriority = 0;

            box.providesContacts = true;
            Different(baseline, Encode(box), "providesContacts");
            box.providesContacts = false;

            box.hasModifiableContacts = true;
            Different(baseline, Encode(box), "hasModifiableContacts");
            box.hasModifiableContacts = false;

            go.SetActive(false);
            Different(baseline, Encode(box), "active hierarchy state");
        }

        [Test]
        public void MeshDigestIsDeterministicGeometrySensitiveAndPresentationBlind()
        {
            Mesh first = Keep(TetraMesh("first"));
            Mesh same = Keep(TetraMesh("presentation-renamed"));
            same.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            same.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };

            ContentHash256 baseline = MapColliderIdentity.MeshGeometryDigest(first);
            Assert.That(MapColliderIdentity.MeshGeometryDigest(first), Is.EqualTo(baseline));
            Assert.That(MapColliderIdentity.MeshGeometryDigest(same), Is.EqualTo(baseline),
                "mesh name, normals and UVs do not participate in collision geometry");

            Vector3[] vertices = same.vertices;
            vertices[0].x += 0.001f;
            same.vertices = vertices;
            Assert.That(MapColliderIdentity.MeshGeometryDigest(same),
                Is.Not.EqualTo(baseline), "a one-millimetre vertex edit must move the digest");

            Mesh unsupported = Keep(new Mesh { name = "lines" });
            unsupported.vertices = new[] { Vector3.zero, Vector3.one };
            unsupported.SetIndices(new[] { 0, 1 }, MeshTopology.Lines, 0);
            Assert.Throws<InvalidOperationException>(
                () => MapColliderIdentity.MeshGeometryDigest(unsupported),
                "non-triangle collision geometry must fail closed");
        }

        [Test]
        public void MeshConvexityAndCookingOptionsAreFieldSensitive()
        {
            GameObject go = NewObject("mesh");
            Mesh mesh = Keep(TetraMesh());
            MeshCollider collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            byte[] baseline = Encode(collider);

            collider.convex = true;
            Different(baseline, Encode(collider), "MeshCollider.convex");
            collider.convex = false;

            collider.cookingOptions = (MeshColliderCookingOptions)0;
            Different(baseline, Encode(collider), "MeshCollider.cookingOptions");
        }

        [Test]
        public void TerrainDigestCoversSizeHeightsAndHoles()
        {
            TerrainData data = Keep(new TerrainData { name = "terrain-test" });
            data.heightmapResolution = 33;
            data.size = new Vector3(32f, 16f, 32f);
            float[,] heights = new float[33, 33];
            data.SetHeights(0, 0, heights);

            ContentHash256 baseline = MapColliderIdentity.TerrainGeometryDigest(data);
            Assert.That(MapColliderIdentity.TerrainGeometryDigest(data), Is.EqualTo(baseline));

            heights[10, 11] = 0.001f;
            data.SetHeights(0, 0, heights);
            Assert.That(MapColliderIdentity.TerrainGeometryDigest(data),
                Is.Not.EqualTo(baseline), "terrain source heights must move the digest");

            data.SetHeights(0, 0, new float[33, 33]);
            bool[,] holes = new bool[data.holesResolution, data.holesResolution];
            holes[3, 4] = true;
            data.SetHoles(0, 0, holes);
            Assert.That(MapColliderIdentity.TerrainGeometryDigest(data),
                Is.Not.EqualTo(baseline), "terrain holes must move the digest");

            holes[3, 4] = false;
            data.SetHoles(0, 0, holes);
            data.size = new Vector3(33f, 16f, 32f);
            Assert.That(MapColliderIdentity.TerrainGeometryDigest(data),
                Is.Not.EqualTo(baseline), "terrain world size must move the digest");
        }

        [Test]
        public void PhysicsMaterialIdentityAndEverySimulationValueAreSensitive()
        {
            GameObject go = NewObject("material");
            BoxCollider box = go.AddComponent<BoxCollider>();
            PhysicsMaterial material = Keep(new PhysicsMaterial("material-presentation"));
            material.dynamicFriction = 0.25f;
            material.staticFriction = 0.5f;
            material.bounciness = 0.1f;
            material.frictionCombine = PhysicsMaterialCombine.Average;
            material.bounceCombine = PhysicsMaterialCombine.Minimum;
            box.sharedMaterial = material;

            const string guid = "00112233445566778899aabbccddeeff";
            byte[] baseline = Encode(box, 41U, guid);

            material.name = "renamed-presentation";
            Assert.That(Encode(box, 41U, guid), Is.EqualTo(baseline),
                "material display name is presentation-only");
            Different(baseline, Encode(box, 41U,
                "10112233445566778899aabbccddeeff"), "physics material identity");

            material.dynamicFriction += 0.000001f;
            Different(baseline, Encode(box, 41U, guid), "dynamicFriction");
            material.dynamicFriction -= 0.000001f;

            material.staticFriction += 0.000001f;
            Different(baseline, Encode(box, 41U, guid), "staticFriction");
            material.staticFriction -= 0.000001f;

            material.bounciness += 0.000001f;
            Different(baseline, Encode(box, 41U, guid), "bounciness");
            material.bounciness -= 0.000001f;

            material.frictionCombine = PhysicsMaterialCombine.Maximum;
            Different(baseline, Encode(box, 41U, guid), "frictionCombine");
            material.frictionCombine = PhysicsMaterialCombine.Average;

            material.bounceCombine = PhysicsMaterialCombine.Multiply;
            Different(baseline, Encode(box, 41U, guid), "bounceCombine");

            Assert.Throws<InvalidOperationException>(() => Encode(box),
                "an assigned material without stable asset identity must fail closed");
        }

        [Test]
        public void UnsupportedSubtypeBodyAndUnclassifiedDataFailClosed()
        {
            GameObject characterObject = NewObject("unsupported-character");
            CharacterController character =
                characterObject.AddComponent<CharacterController>();
            Assert.That(
                Assert.Throws<InvalidOperationException>(
                    () => MapColliderIdentity.CaptureStaticLevel(character, 8U)).Message,
                Does.Contain("unsupported static collider subtype"));

            GameObject bodyObject = NewObject("dynamic-body");
            BoxCollider bodyCollider = bodyObject.AddComponent<BoxCollider>();
            bodyObject.AddComponent<Rigidbody>();
            Assert.That(
                Assert.Throws<InvalidOperationException>(
                    () => MapColliderIdentity.CaptureStaticLevel(bodyCollider, 9U)).Message,
                Does.Contain("may not be attached"));

            var invalidShape = new MapColliderShapeData(
                MapColliderShapeKind.Box,
                0, 0, 0, 1000, 1000, 1000,
                1, 0, 0, false, 0, default);
            Assert.That(
                Assert.Throws<InvalidOperationException>(
                    () => invalidShape.ValidateOrThrow(10U)).Message,
                Does.Contain("outside its explicit canonical rule"));
        }
    }
}
