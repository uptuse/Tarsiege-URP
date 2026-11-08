using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Pins the player-facing terminology from the Let Gravity Wait brand bible.
    /// Internal asset ids, serialized names, and networking symbols intentionally remain legacy-safe.
    /// </summary>
    public sealed class BrandVocabularyTests
    {
        static readonly IReadOnlyDictionary<string, string> Frames =
            new Dictionary<string, string>
            {
                { "Light", "Light — Kite" },
                { "Medium", "Medium — Roamer" },
                { "Heavy", "Heavy — Breaker" },
            };

        static readonly IReadOnlyDictionary<string, string> Weapons =
            new Dictionary<string, string>
            {
                { "Spinfusor", "Disc Launcher" },
                { "Chaingun", "Chain Cannon" },
                { "Blaster", "Blaster" },
                { "Plasma", "Plasma Rifle" },
                { "GrenadeLauncher", "Grenade Launcher" },
                { "LaserRifle", "Laser Rifle" },
                { "Mortar", "Siege Mortar" },
                { "MissileLauncher", "Missile Launcher" },
                { "Elf", "Drain Beam" },
                { "Shocklance", "Shock Lance" },
                { "RepairTool", "Mender" },
                { "TargetingLaser", "Marker" },
                { "HandGrenade", "Burst Grenade" },
                { "Mine", "Grip Mine" },
                { "VehicleBlaster", "Pulse Cannon" },
                { "HavocBomb", "Drop Bomb" },
            };

        static readonly IReadOnlyDictionary<string, string> Rigs =
            new Dictionary<string, string>
            {
                { "AmmoPack", "Reserve Rig" },
                { "EnergyPack", "Surge Rig" },
                { "ShieldPack", "Aegis Rig" },
                { "RepairPack", "Mend Rig" },
                { "JammerPack", "Hush Rig" },
                { "CloakPack", "Veil Rig" },
                { "DeployInvStation", "Field Cache" },
                { "DeployTurret", "Field Sentry" },
                { "DeployPulseSensor", "Pulse Beacon" },
                { "DeployMotionSensor", "Trip Sensor" },
                { "SatchelPack", "Breach Charge" },
            };

        static readonly IReadOnlyDictionary<string, string> Vehicles =
            new Dictionary<string, string>
            {
                { "Shrike", "Dart" },
                { "Sparrow", "Kestrel" },
                { "Havoc", "Rook" },
                { "R35", "Caravan R-35" },
            };

        [Test]
        public void ProductAndFactionPresentation_MatchesTheBrandBible()
        {
            Assert.That(PlayerSettings.productName, Is.EqualTo("Let Gravity Wait"));
            Assert.That(TeamUtil.DisplayName(Team.Alpha), Is.EqualTo("Gale"));
            Assert.That(TeamUtil.DisplayName(Team.Beta), Is.EqualTo("Forge"));
            Assert.That((Color32)TeamUtil.AccentColor(Team.Alpha),
                Is.EqualTo(new Color32(0x25, 0xD9, 0x82, 0xFF)));
            Assert.That((Color32)TeamUtil.AccentColor(Team.Beta),
                Is.EqualTo(new Color32(0xFF, 0x6B, 0x2C, 0xFF)));
        }

        [Test]
        public void CanonicalContentDefinitions_UsePlayerFacingNames()
        {
            AssertNames(Resources.LoadAll<ArmorDefinition>("Data/Armors"), Frames);
            AssertNames(Resources.LoadAll<WeaponDefinition>("Data/Weapons"), Weapons);
            AssertNames(Resources.LoadAll<PackDefinition>("Data/Packs"), Rigs);
            AssertNames(Resources.LoadAll<VehicleDefinition>("Data/Vehicles"), Vehicles);
        }

        [TestCase("Prefabs/Player/Player", "Rider")]
        [TestCase("Prefabs/BaseObjects/InventoryStation", "Armory")]
        [TestCase("Prefabs/BaseObjects/VehicleStation", "Hangar")]
        [TestCase("Prefabs/BaseObjects/BaseTurret", "Sentry")]
        [TestCase("Prefabs/BaseObjects/ForceField", "Field Gate")]
        [TestCase("Prefabs/BaseObjects/Generator", "Generator")]
        [TestCase("Prefabs/BaseObjects/PulseSensorMast", "Pulse Sensor")]
        public void CanonicalPrefabHealth_UsesPlayerFacingName(string resourcePath, string expected)
        {
            GameObject prefab = Resources.Load<GameObject>(resourcePath);
            Assert.That(prefab, Is.Not.Null, resourcePath + " is missing");

            Health health = prefab.GetComponentInChildren<Health>(true);
            Assert.That(health, Is.Not.Null, resourcePath + " has no Health component");
            Assert.That(health.displayName, Is.EqualTo(expected));
        }

        [Test]
        public void ControlCatalog_TeachesDriftAndFly_NotDevelopmentMovementTerms()
        {
            string[] actions = PlayerInputRelay.BindingCatalog().Select(row => row.action).ToArray();
            Assert.That(actions, Has.Some.EqualTo("Drift"));
            Assert.That(actions, Has.Some.Contains("Fly"));

            foreach (string action in actions)
            {
                Assert.That(action.IndexOf("ski", StringComparison.OrdinalIgnoreCase), Is.EqualTo(-1),
                    "Public control label leaked a development term: " + action);
                Assert.That(action.IndexOf("glue", StringComparison.OrdinalIgnoreCase), Is.EqualTo(-1),
                    "Public control label leaked a development term: " + action);
            }
        }

        static void AssertNames<T>(IEnumerable<T> assets,
            IReadOnlyDictionary<string, string> expected) where T : ScriptableObject
        {
            T[] loaded = assets.OrderBy(asset => asset.name, StringComparer.Ordinal).ToArray();
            Assert.That(loaded.Length, Is.EqualTo(expected.Count),
                typeof(T).Name + " count changed; update the brand vocabulary table deliberately.");

            foreach (T asset in loaded)
            {
                Assert.That(expected.TryGetValue(asset.name, out string displayName), Is.True,
                    "Unreviewed player-facing definition: " + asset.name);

                string actual = asset switch
                {
                    ArmorDefinition frame => frame.displayName,
                    WeaponDefinition weapon => weapon.displayName,
                    PackDefinition rig => rig.displayName,
                    VehicleDefinition vehicle => vehicle.displayName,
                    _ => null,
                };
                Assert.That(actual, Is.EqualTo(displayName), asset.name);
            }
        }
    }
}
