using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Manifest closure step 1b: the canonical manifest per the adversarial ruling.
    /// Pins the §C8 properties — generated-table/TSV drift, determinism, EXACT-set
    /// coverage (the anti-masquerade contract: everything inventoried is present and
    /// nothing else, with row 6101 pinned absent until step 2), presentation-field
    /// immunity, gameplay-field sensitivity per kind, protocol-id integrity, and
    /// fail-closed identity. No hash produced here is bound anywhere.
    /// </summary>
    [TestFixture]
    public sealed class C4CanonicalManifestTests
    {
        static string InventoryPath => Path.Combine(
            Application.dataPath, "..", "Tools", "boundary", "a2", "content-manifest.tsv");

        static string NetworkPrefabInventoryPath => Path.Combine(
            Application.dataPath, "..", "Tools", "boundary", "a2", "network-prefabs.tsv");


        static Dictionary<uint, string> InventoryRows()
        {
            var rows = new Dictionary<uint, string>();
            foreach (string raw in File.ReadAllLines(InventoryPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("stable_id"))
                    continue;
                string[] parts = raw.Split('\t');
                rows.Add(uint.Parse(parts[0]), parts[1]);
            }
            foreach (string raw in File.ReadAllLines(NetworkPrefabInventoryPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") ||
                    line.StartsWith("prefab_path"))
                    continue;
                string[] parts = raw.Split('\t');
                rows.Add(uint.Parse(parts[1]), "NetworkPrefab");
            }

            return rows;
        }

        [Test]
        public void GeneratedTablesMatchTheInventory()
        {
            Dictionary<uint, string> rows = InventoryRows();
            var generated = new Dictionary<uint, string>();
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.Armor)
                generated.Add(pair.Value, "Armor");
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.Weapon)
                generated.Add(pair.Value, "Weapon");
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.Pack)
                generated.Add(pair.Value, "Pack");
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.Vehicle)
                generated.Add(pair.Value, "Vehicle");
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.TurretBarrel)
                generated.Add(pair.Value, "TurretBarrel");
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.NetworkPrefab)
                generated.Add(pair.Value, "NetworkPrefab");

            generated.Add(ContentManifestIds.SettingsDynamicsManagerId, "PhysicsSettings");
            generated.Add(ContentManifestIds.SettingsTimeManagerId, "PhysicsSettings");
            generated.Add(ContentManifestIds.MapRevisionId, "MapColliderRevision");

            Assert.That(generated.Count, Is.EqualTo(rows.Count),
                "gen_manifest_ids.py output has drifted from the TSV — regenerate");
            foreach (KeyValuePair<uint, string> row in rows)
            {
                Assert.That(generated.ContainsKey(row.Key), $"id {row.Key} missing");
                Assert.That(generated[row.Key], Is.EqualTo(row.Value), $"id {row.Key} kind");
            }
        }

        [Test]
        public void BuildIsDeterministic()
        {
            SimulationContentManifest first = CanonicalManifestSource.Build();
            SimulationContentManifest second = CanonicalManifestSource.Build();
            Assert.That(first.Entries.Count, Is.GreaterThan(0));
            Assert.That(second.Hash, Is.EqualTo(first.Hash));
        }

        [Test]
        public void CoverageIsTheExactInventory()
        {
            var built = new HashSet<uint>();
            foreach (SimulationContentEntry entry in CanonicalManifestSource.Build().Entries)
                built.Add(entry.Id.Value);

            var expected = new HashSet<uint>(InventoryRows().Keys);

            Assert.That(built.Count, Is.GreaterThan(0));
            Assert.That(built.SetEquals(expected), Is.True,
                "the built id set must equal the frozen inventory EXACTLY — a partial " +
                "or padded manifest may not masquerade as canonical");
            // Step 2 landed the authored collider identity behind row 6101; the pin
            // flipped from "absent" to "required" in the same change.
            Assert.That(built.Contains(ContentManifestIds.MapRevisionId), Is.True,
                "6101 must be built now that authored collider identity exists");
        }

        [Test]
        public void PresentationFieldsDoNotMoveTheEncoding()
        {
            ArmorDefinition armor = Resources.LoadAll<ArmorDefinition>(TarsiegePaths.ArmorDir)[0];
            ArmorDefinition armorCopy = UnityEngine.Object.Instantiate(armor);
            HitscanWeaponDef hitscan = null;
            foreach (WeaponDefinition candidate in
                     Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir))
                if (candidate is HitscanWeaponDef found) { hitscan = found; break; }
            Assert.That(hitscan, Is.Not.Null, "no hitscan weapon in Resources");
            HitscanWeaponDef hitscanCopy = UnityEngine.Object.Instantiate(hitscan);
            try
            {
                armorCopy.name = armor.name;
                armorCopy.displayName = "Different Display Name";
                Assert.That(
                    CanonicalManifestSource.EncodeArmor(armorCopy, ContentManifestIds.Weapon),
                    Is.EqualTo(CanonicalManifestSource.EncodeArmor(armor, ContentManifestIds.Weapon)));

                hitscanCopy.name = hitscan.name;
                hitscanCopy.displayName = "Renamed";
                hitscanCopy.reticleId = "other_reticle";
                hitscanCopy.viewmodelId = "other_view";
                hitscanCopy.tracerFxName = "FX_Other";
                hitscanCopy.impactFxName = "FX_OtherImpact";
                Assert.That(
                    CanonicalManifestSource.EncodeWeapon(hitscanCopy),
                    Is.EqualTo(CanonicalManifestSource.EncodeWeapon(hitscan)),
                    "reticle/viewmodel/FX names are presentation");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(armorCopy);
                UnityEngine.Object.DestroyImmediate(hitscanCopy);
            }
        }

        [Test]
        public void GameplayFieldsMoveTheEncoding()
        {
            ArmorDefinition armor = Resources.LoadAll<ArmorDefinition>(TarsiegePaths.ArmorDir)[0];
            ArmorDefinition armorCopy = UnityEngine.Object.Instantiate(armor);
            ProjectileWeaponDef projectile = null;
            foreach (WeaponDefinition candidate in
                     Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir))
                if (candidate is ProjectileWeaponDef found) { projectile = found; break; }
            Assert.That(projectile, Is.Not.Null, "no projectile weapon in Resources");
            ProjectileWeaponDef projectileCopy = UnityEngine.Object.Instantiate(projectile);
            TurretBarrelDef barrel =
                Resources.LoadAll<TurretBarrelDef>(TarsiegePaths.TurretDir)[0];
            TurretBarrelDef barrelCopy = UnityEngine.Object.Instantiate(barrel);
            try
            {
                armorCopy.name = armor.name;
                armorCopy.mass += 1f;
                Assert.That(
                    CanonicalManifestSource.EncodeArmor(armorCopy, ContentManifestIds.Weapon),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeArmor(armor, ContentManifestIds.Weapon)));

                // A loadout-legality change is a compatibility change.
                var forbidden = new List<string>(armor.forbiddenWeapons ?? new string[0]);
                foreach (string name in ContentManifestIds.Weapon.Keys)
                    if (!forbidden.Contains(name)) { forbidden.Add(name); break; }
                armorCopy.mass = armor.mass;
                armorCopy.forbiddenWeapons = forbidden.ToArray();
                Assert.That(
                    CanonicalManifestSource.EncodeArmor(armorCopy, ContentManifestIds.Weapon),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeArmor(armor, ContentManifestIds.Weapon)));

                projectileCopy.name = projectile.name;
                projectileCopy.damage += 5f;
                Assert.That(
                    CanonicalManifestSource.EncodeWeapon(projectileCopy),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeWeapon(projectile)));

                barrelCopy.name = barrel.name;
                barrelCopy.projectile = projectileCopy;
                projectileCopy.name = "NotARegisteredWeapon";
                Assert.Throws<InvalidOperationException>(() =>
                    CanonicalManifestSource.EncodeBarrel(barrelCopy, ContentManifestIds.Weapon),
                    "an unresolvable projectile link must fail closed");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(armorCopy);
                UnityEngine.Object.DestroyImmediate(projectileCopy);
                UnityEngine.Object.DestroyImmediate(barrelCopy);
            }
        }

        [Test]
        public void WeaponAssetNamesEqualTheirWeaponIdsAndResolveProtocolIds()
        {
            int seen = 0;
            foreach (string dir in new[] { TarsiegePaths.WeaponDir, TarsiegePaths.TurretDir })
                foreach (WeaponDefinition weapon in Resources.LoadAll<WeaponDefinition>(dir))
                {
                    seen++;
                    Assert.That(weapon.weaponId, Is.EqualTo(weapon.name), weapon.name);
                    Assert.That(
                        WeaponTypeIds.TryFromLegacyWeaponId(weapon.weaponId, out _),
                        Is.True, weapon.name);
                    Assert.That(
                        ContentManifestIds.Weapon.ContainsKey(weapon.name),
                        Is.True, weapon.name);
                }
            Assert.That(seen, Is.EqualTo(ContentManifestIds.Weapon.Count),
                "every inventoried weapon must load from Resources");
        }

        [Test]
        public void SettingsEncodersAreQuantizedAndDeterministic()
        {
            byte[] dynamics = CanonicalManifestSource.EncodePhysicsDynamics(
                new Vector3(0f, -9.81f, 0f), 6, 1, 2f, 0.005f, 0.01f);
            Assert.That(dynamics, Is.EqualTo(CanonicalManifestSource.EncodePhysicsDynamics(
                new Vector3(0f, -9.81f, 0f), 6, 1, 2f, 0.005f, 0.01f)));

            byte[] sixty = CanonicalManifestSource.EncodeTimeSettings(1f / 60f, 1f / 3f);
            byte[] fifty = CanonicalManifestSource.EncodeTimeSettings(1f / 50f, 1f / 3f);
            Assert.That(sixty, Is.Not.EqualTo(fifty),
                "micro quantization must distinguish real timestep drift");
        }

        [Test]
        public void MissingIdentityFailsClosed()
        {
            var empty = new Dictionary<string, uint>();
            Assert.Throws<InvalidOperationException>(() =>
                CanonicalManifestSource.Build(
                    empty, ContentManifestIds.Weapon, ContentManifestIds.Pack,
                    ContentManifestIds.Vehicle, ContentManifestIds.TurretBarrel));
            Assert.Throws<ArgumentNullException>(() =>
                CanonicalManifestSource.Build(
                    null, ContentManifestIds.Weapon, ContentManifestIds.Pack,
                    ContentManifestIds.Vehicle, ContentManifestIds.TurretBarrel));

            ArmorDefinition armor = Resources.LoadAll<ArmorDefinition>(TarsiegePaths.ArmorDir)[0];
            ArmorDefinition copy = UnityEngine.Object.Instantiate(armor);
            try
            {
                copy.forbiddenWeapons = new[] { "NotARegisteredWeapon" };
                Assert.Throws<InvalidOperationException>(() =>
                    CanonicalManifestSource.EncodeArmor(copy, ContentManifestIds.Weapon),
                    "an unknown forbidden-weapon name must fail closed");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }
    }
}
