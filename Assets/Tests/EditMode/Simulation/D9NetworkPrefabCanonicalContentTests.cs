using System;

using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Lifecycle
{
    [TestFixture]
    public sealed class D9NetworkPrefabCanonicalContentTests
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
        public void GeneratedRowsExactlyCoverRegisteredPrefabInventory()
        {
            NetworkPrefabRevisionEntry[] rows = NetworkPrefabRevision.Entries();
            // 7001 Player, 7002 Vehicle_R35, 7003 Vehicle_Sparrow, 7004 Proj_Disc,
            // 7005 Proj_Blaster, 7006 Proj_Plasma, 7007 Proj_Mortar, 7008 Proj_Grenade,
            // 7009 Proj_Bomb — the projectile-repeats wave took 7004's exemplar and
            // applied it to the five remaining PLAIN projectiles.
            //
            // 7010 Proj_TurretAA, 7011 Proj_TurretPlasma, 7012 Proj_TurretMortar,
            // 7013 Dep_Turret, 7014 Dep_Mine — the base-defense wave. The three turret
            // projectiles took the same one-call-site recipe (PrefabForge.SaveProjectile
            // asks the ledger), and the two deployables are the FIRST non-projectile,
            // non-vehicle content in this table: PrefabForge.SaveDeployable now asks the
            // ledger the same way.
            //
            // 7015 Dep_InvStation, 7016 Dep_PulseSensor, 7017 Dep_MotionSensor,
            // 7018 Dep_Satchel — the deployables-breadth wave, which finished the set. The
            // two the base-defense wave took were the two that already had an authority
            // stand-down; this wave supplied the missing one (InventoryStation's pad gate)
            // and recorded, for the sensors and the satchel, WHY none was needed. Every
            // deployable in Resources/Prefabs/Deployables is now registered.
            //
            // STILL OUT BY DESIGN, and each for its own reason: Proj_Missile and
            // Proj_DiscBE (Missile is homing, so ProjectileCatalog excludes it and F7 owns
            // it; DiscBE is a feel-test variant nothing in the shipping loadout fires), and
            // the seven BaseObjects prefabs — Generator, ForceField, ForceField_Large,
            // InventoryStation, PulseSensorMast, VehicleStation and BaseTurret — every one
            // of which is SCENE-AUTHORED: both peers load them from the scene, so an
            // in-scene-placed NetworkObject would be a different NGO mechanism (scene
            // migration plus GlobalObjectIdHash matching) and admitting one here would be a
            // second lifecycle wearing this one's costume. What those seven need is state
            // replication, which is a protocol atom and NOT a row in this table. So this
            // literal is 18 and not 27.
            //
            // This literal is the pin that makes a SILENT registration loud: NGO's
            // NetworkPrefabProcessor auto-registers any imported prefab carrying a
            // NetworkObject, so "the inventory grew and every table agreed" is exactly
            // the failure mode. Bump it only alongside a network-prefabs.tsv row, a
            // feature-dod.tsv record, and a regenerated NetworkPrefabRevision.g.cs
            // (Tarsiege/Build/Forge Network Prefab Content).
            Assert.That(rows.Length, Is.EqualTo(18));
            Assert.That(rows.Length, Is.EqualTo(ContentManifestIds.NetworkPrefab.Count));
            uint previous = 0U;
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i].ValidateOrThrow();
                Assert.That(rows[i].StableContentId, Is.GreaterThan(previous));
                Assert.That(ContentManifestIds.NetworkPrefab.Values.Contains(
                    rows[i].StableContentId), Is.True);
                previous = rows[i].StableContentId;
            }

            SimulationContentManifest manifest = CanonicalManifestSource.Build();
            for (int i = 0; i < rows.Length; i++)
            {
                SimulationContentEntry found = default;
                bool seen = false;
                for (int e = 0; e < manifest.Entries.Count; e++)
                    if (manifest.Entries[e].Id.Value == rows[i].StableContentId)
                    {
                        found = manifest.Entries[e];
                        seen = true;
                        break;
                    }
                Assert.That(seen, Is.True);
                Assert.That(found.Kind, Is.EqualTo(SimulationContentKind.NetworkPrefab));
                Assert.That(found.SchemaVersion,
                    Is.EqualTo(CanonicalManifestSource.NetworkPrefabPayloadSchemaVersion));
            }
        }

        [Test]
        public void GeneratedRowsMatchLivePrefabCanonicalization()
        {
            NetworkPrefabRevisionEntry[] rows = NetworkPrefabRevision.Entries();
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.NetworkPrefab)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(pair.Key);
                Assert.That(prefab, Is.Not.Null, pair.Key);
                ContentHash256 actual = Digest(prefab);
                NetworkPrefabRevisionEntry expected = Array.Find(
                    rows, row => row.StableContentId == pair.Value);
                Assert.That(actual, Is.EqualTo(expected.CanonicalDigest), pair.Key);
            }
        }

        [Test]
        public void PlayerMotorEverySerializedSimConfigFieldIsSensitive()
        {
            GameObject root = CreatePlayerSurface();
            PlayerMotor motor = root.GetComponent<PlayerMotor>();
            string[] fields = NetworkPrefabCanonicalizer.SerializedSimConfigFieldNames(root);
            // 58 -> 68: the ski-glue prototype added experimentalSkiGlue + nine
            // glue tunables, all SimConfig on the Player network prefab (their
            // digests regenerate via ForgeNetworkPrefabContent in the same change).
            // 68 -> 73: glue thrust pair + ski low-speed assist pair (2026-08 feel
            // lanes), then surfaceSnapMaxRate (2026-09-02 ski-engage settle cap).
            // Digests re-stamped via ForgeNetworkPrefabContent in the same change.
            Assert.That(Array.FindAll(fields,
                name => name.StartsWith("Tarsiege.PlayerMotor.", StringComparison.Ordinal)).Length,
                Is.EqualTo(73));

            foreach (FieldInfo field in SerializedSimConfigFields(typeof(PlayerMotor)))
            {
                ContentHash256 before = Digest(root);
                object previous = field.GetValue(motor);
                if (field.FieldType == typeof(float))
                    field.SetValue(motor, (float)previous + 0.125f);
                else if (field.FieldType == typeof(int))
                    field.SetValue(motor, (int)previous + 1);
                else if (field.FieldType == typeof(bool))
                    field.SetValue(motor, !(bool)previous);
                else if (field.FieldType == typeof(ArmorDefinition))
                {
                    var armor = ScriptableObject.CreateInstance<ArmorDefinition>();
                    armor.name = "Medium";
                    _created.Add(armor);
                    field.SetValue(motor, armor);
                }
                else
                    Assert.Fail("Unexercised PlayerMotor SimConfig type " + field.FieldType);

                Assert.That(Digest(root), Is.Not.EqualTo(before),
                    "field was not represented: " + field.Name);
                field.SetValue(motor, previous);
            }
        }

        [Test]
        public void GroundProbeQueryFieldsAreSensitiveAndVisualSmoothingIsExcluded()
        {
            GameObject root = CreatePlayerSurface();
            GroundProbe probe = root.GetComponent<GroundProbe>();
            string[] fields = NetworkPrefabCanonicalizer.SerializedSimConfigFieldNames(root);
            // 2 -> 3: restStepOffset (2026-09-02) — the armor-authored reach basis
            // that decouples grounded reach from the ski key's stepOffset zeroing
            // (F0062). It decides Grounded, so it is sim-sensitive by definition.
            Assert.That(Array.FindAll(fields,
                name => name.StartsWith("Tarsiege.GroundProbe.", StringComparison.Ordinal)).Length,
                Is.EqualTo(3));
            Assert.That(fields, Does.Contain("Tarsiege.GroundProbe.probeDistance"));
            Assert.That(fields, Does.Contain("Tarsiege.GroundProbe.normalSampleRadius"));
            Assert.That(fields, Does.Contain("Tarsiege.GroundProbe.restStepOffset"));
            Assert.That(fields, Does.Not.Contain("Tarsiege.GroundProbe.normalSmoothing"));

            ContentHash256 baseline = Digest(root);
            probe.probeDistance += 0.01f;
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
            probe.probeDistance -= 0.01f;

            baseline = Digest(root);
            probe.normalSampleRadius += 0.01f;
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
            probe.normalSampleRadius -= 0.01f;

            baseline = Digest(root);
            probe.normalSmoothing += 100f;
            Assert.That(Digest(root), Is.EqualTo(baseline));
        }

        [Test]
        public void GameplayLayerColliderMaterialAndRigidbodyPropertiesAreSensitive()
        {
            GameObject root = NewGameObject("vehicle");
            root.layer = 7;
            BoxCollider collider = root.AddComponent<BoxCollider>();
            Rigidbody body = root.AddComponent<Rigidbody>();

            ContentHash256 baseline = Digest(root);
            root.layer = 6;
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
            root.layer = 7;

            baseline = Digest(root);
            collider.size += Vector3.one * 0.25f;
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
            collider.size -= Vector3.one * 0.25f;

            var material = new PhysicsMaterial("canonical-test");
            _created.Add(material);
            collider.sharedMaterial = material;
            ContentHash256 assigned = Digest(root);
            material.dynamicFriction += 0.1f;
            Assert.That(Digest(root), Is.Not.EqualTo(assigned));
            material.dynamicFriction -= 0.1f;

            baseline = Digest(root);
            body.mass += 1f;
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
        }

        [Test]
        public void PresentationOnlyComponentsNamesAndVisualNormalDoNotMoveDigest()
        {
            GameObject root = CreatePlayerSurface();
            ContentHash256 baseline = Digest(root);
            root.name = "renamed presentation label";
            GameObject visual = NewGameObject("visual-only");
            visual.transform.SetParent(root.transform, false);
            visual.AddComponent<MeshFilter>();
            visual.AddComponent<MeshRenderer>();
            root.GetComponent<PlayerMotor>().enableRenderInterpolation =
                !root.GetComponent<PlayerMotor>().enableRenderInterpolation;
            root.GetComponent<GroundProbe>().normalSmoothing += 7f;
            Assert.That(Digest(root), Is.EqualTo(baseline));
        }

        [Test]
        public void MissingScriptAndUnknownReferencedContentFailClosed()
        {
            GameObject root = CreatePlayerSurface();
            root.GetComponent<PlayerMotor>().armor.name = "NoStableId";
            Assert.Throws<InvalidOperationException>(() => Digest(root));
        }

        GameObject CreatePlayerSurface()
        {
            GameObject root = NewGameObject("player");
            root.SetActive(false);
            root.layer = 6;
            root.AddComponent<CharacterController>();
            PlayerMotor motor = root.AddComponent<PlayerMotor>();
            root.AddComponent<GroundProbe>();
            root.AddComponent<EnergyPool>();
            root.AddComponent<Health>();
            WeaponController weapon = root.AddComponent<WeaponController>();
            weapon.muzzle = root.transform;
            var armor = ScriptableObject.CreateInstance<ArmorDefinition>();
            armor.name = "Heavy";
            _created.Add(armor);
            motor.armor = armor;
            return root;
        }

        GameObject NewGameObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        static List<FieldInfo> SerializedSimConfigFields(Type type)
        {
            var result = new List<FieldInfo>();
            FieldInfo[] fields = type.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (field.IsStatic || field.IsNotSerialized ||
                    !(field.IsPublic ||
                      Attribute.IsDefined(field, typeof(SerializeField), true)))
                    continue;
                var sim = (SimFieldAttribute)Attribute.GetCustomAttribute(
                    field, typeof(SimFieldAttribute), true);
                if (sim != null && sim.Classification == SimFieldClass.SimConfig)
                    result.Add(field);
            }
            return result;
        }

        static ContentHash256 Digest(GameObject root)
        {
            return NetworkPrefabCanonicalizer.ComputeDigest(
                root, ResolveStableContentId,
                material => material == null
                    ? null : "0123456789abcdef0123456789abcdef");
        }

        static uint ResolveStableContentId(Object asset)
        {
            if (asset == null) return 0U;
            uint id;
            if (asset is ArmorDefinition &&
                ContentManifestIds.Armor.TryGetValue(asset.name, out id)) return id;
            if (asset is WeaponDefinition &&
                ContentManifestIds.Weapon.TryGetValue(asset.name, out id)) return id;
            if (asset is PackDefinition &&
                ContentManifestIds.Pack.TryGetValue(asset.name, out id)) return id;
            if (asset is VehicleDefinition &&
                ContentManifestIds.Vehicle.TryGetValue(asset.name, out id)) return id;
            if (asset is TurretBarrelDef &&
                ContentManifestIds.TurretBarrel.TryGetValue(asset.name, out id)) return id;
            return 0U;
        }
    

        [Test]
        public void InactiveRootStillHashesChildActiveSelf()
        {
            GameObject root = CreatePlayerSurface();
            GameObject child = NewGameObject("gameplay-child");
            child.transform.SetParent(root.transform, false);
            child.AddComponent<Health>();
            Assert.That(root.activeInHierarchy, Is.False);
            Assert.That(child.activeInHierarchy, Is.False);
            Assert.That(child.activeSelf, Is.True);

            ContentHash256 baseline = Digest(root);
            child.SetActive(false);
            Assert.That(child.activeInHierarchy, Is.False);
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
        }

        [Test]
        public void PresentationOnlySiblingBeforeGameplayNodeDoesNotMoveDigest()
        {
            GameObject root = NewGameObject("root");
            GameObject gameplay = NewGameObject("node");
            gameplay.transform.SetParent(root.transform, false);
            gameplay.AddComponent<Health>();
            ContentHash256 baseline = Digest(root);

            GameObject visual = NewGameObject("node");
            visual.transform.SetParent(root.transform, false);
            visual.AddComponent<MeshRenderer>();
            visual.transform.SetSiblingIndex(0);

            Assert.That(Digest(root), Is.EqualTo(baseline));
        }

        [Test]
        public void UnclassifiedSerializedComponentFailsClosed()
        {
            GameObject root = NewGameObject("root");
            root.AddComponent<D9UnclassifiedPrefabComponent>();
            InvalidOperationException error =
                Assert.Throws<InvalidOperationException>(() => Digest(root));
            Assert.That(error.Message, Does.Contain("unclassified"));
        }

        [Test]
        public void SimConfigBearingComponentOutsideAllowlistIsDiscoveredAndSensitive()
        {
            GameObject root = NewGameObject("root");
            D9DiscoveredPrefabComponent component =
                root.AddComponent<D9DiscoveredPrefabComponent>();
            ContentHash256 baseline = Digest(root);
            component.gameplayValue += 1f;
            Assert.That(Digest(root), Is.Not.EqualTo(baseline));
        }

        public sealed class D9UnclassifiedPrefabComponent : MonoBehaviour
        {
            public float gameplayValue = 1f;
        }

        public sealed class D9DiscoveredPrefabComponent : MonoBehaviour
        {
            [SimField(SimFieldClass.SimConfig)]
            public float gameplayValue = 1f;
        }
}
}
