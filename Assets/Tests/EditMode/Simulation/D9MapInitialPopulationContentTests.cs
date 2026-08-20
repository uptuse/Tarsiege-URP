using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;

using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Lifecycle
{
    [TestFixture]
    public sealed class D9MapInitialPopulationContentTests
    {
        readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            _created.Clear();
        }

        [Test]
        public void ShippingArtifactExactlyMatchesEveryHealthOwnedSceneEntity()
        {
            List<MapInitialPopulationSource> sources = ShippingSources();
            MapInitialPopulationRevisionEntry generated =
                MapInitialPopulationRevision.Entry();
            generated.ValidateOrThrow();

            Assert.That(sources.Count, Is.EqualTo(31));
            Assert.That(generated.EntityCount, Is.EqualTo(sources.Count));
            Assert.That(sources.FindAll(
                row => row.GameObject.GetComponent<Generator>() != null).Count,
                Is.EqualTo(2));
            Assert.That(sources.FindAll(
                row => row.GameObject.GetComponent<BaseTurret>() != null).Count,
                Is.EqualTo(6));
            Assert.That(sources.FindAll(
                row => row.GameObject.GetComponent<VehicleRoot>() != null).Count,
                Is.EqualTo(8));
            Assert.That(sources.FindAll(
                row => row.GameObject.GetComponent<TargetDummy>() != null).Count,
                Is.EqualTo(6));

            Assert.That(Digest(sources), Is.EqualTo(generated.CanonicalDigest));
        }

        [Test]
        public void IdentityTransformLayerInitialStateAndCollisionAreSensitive()
        {
            GameObject entity = NewEntity();
            var sources = new List<MapInitialPopulationSource>
            {
                new MapInitialPopulationSource("/Root#0/Entity#0", entity)
            };

            ContentHash256 baseline = Digest(sources);
            sources[0] = new MapInitialPopulationSource("/Root#0/Entity#1", entity);
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));
            sources[0] = new MapInitialPopulationSource("/Root#0/Entity#0", entity);

            baseline = Digest(sources);
            entity.transform.position += Vector3.right;
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));
            entity.transform.position -= Vector3.right;

            baseline = Digest(sources);
            entity.layer = 9;
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));
            entity.layer = 0;

            Health health = entity.GetComponent<Health>();
            baseline = Digest(sources);
            health.maxHealth += 1f;
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));
            health.maxHealth -= 1f;

            baseline = Digest(sources);
            health.team = Team.Beta;
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));
            health.team = Team.Alpha;

            BoxCollider collider = entity.GetComponent<BoxCollider>();
            baseline = Digest(sources);
            collider.center += Vector3.up;
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));
        }

        [Test]
        public void ArchetypeReferencesAndPopulationMembershipAreSensitiveButNamesAreNot()
        {
            GameObject entity = NewEntity();
            var sources = new List<MapInitialPopulationSource>
            {
                new MapInitialPopulationSource("/Root#0/Entity#0", entity)
            };
            ContentHash256 baseline = Digest(sources);
            entity.name = "presentation rename";
            Assert.That(Digest(sources), Is.EqualTo(baseline));

            GameObject second = NewEntity();
            sources.Add(new MapInitialPopulationSource("/Root#0/Entity#1", second));
            Assert.That(Digest(sources), Is.Not.EqualTo(baseline));

            VehicleRoot vehicle = entity.AddComponent<VehicleRoot>();
            var definition = ScriptableObject.CreateInstance<VehicleDefinition>();
            definition.name = "R35";
            _created.Add(definition);
            vehicle.def = definition;
            ContentHash256 withVehicle = Digest(sources);
            definition.name = "Sparrow";
            Assert.That(Digest(sources), Is.Not.EqualTo(withVehicle));
        }

        GameObject NewEntity()
        {
            var go = new GameObject("entity");
            _created.Add(go);
            Health health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.team = Team.Alpha;
            health.category = HealthCategory.BaseObject;
            health.destroyOnDeath = false;
            go.AddComponent<TargetableEntity>().team = Team.Alpha;
            go.AddComponent<BoxCollider>();
            return go;
        }
        static List<MapInitialPopulationSource> ShippingSources()
        {
            if (SceneManager.GetActiveScene().path !=
                "Assets/Scenes/TarsiegeSandbox.unity")
                EditorSceneManager.OpenScene(
                    "Assets/Scenes/TarsiegeSandbox.unity",
                    OpenSceneMode.Single);
            Scene scene = SceneManager.GetActiveScene();
            var keys = new Dictionary<GameObject, string>();
            foreach ((string key, GameObject go) in
                     MapColliderIdentity.EnumerateColliderObjects(scene))
                keys[go] = key;

            Health[] health = Object.FindObjectsByType<Health>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var sources = new List<MapInitialPopulationSource>(health.Length);
            for (int i = 0; i < health.Length; i++)
            {
                Assert.That(keys.TryGetValue(health[i].gameObject, out string key),
                    Is.True, health[i].name);
                sources.Add(new MapInitialPopulationSource(
                    key, health[i].gameObject));
            }
            return sources;
        }

        static ContentHash256 Digest(
            IReadOnlyList<MapInitialPopulationSource> sources) =>
            MapInitialPopulationCanonicalizer.ComputeDigest(
                sources,
                asset =>
                {
                    uint id;
                    if (asset is VehicleDefinition &&
                        ContentManifestIds.Vehicle.TryGetValue(asset.name, out id)) return id;
                    if (asset is TurretBarrelDef &&
                        ContentManifestIds.TurretBarrel.TryGetValue(asset.name, out id)) return id;
                    return 0U;
                },
                material =>
                {
                    if (material == null) return null;
                    string path = AssetDatabase.GetAssetPath(material);
                    return string.IsNullOrEmpty(path)
                        ? "0123456789abcdef0123456789abcdef"
                        : AssetDatabase.AssetPathToGUID(path);
                });
    }
}
