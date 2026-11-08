using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Pins the player-facing side of the Let Gravity Wait migration. Legacy names remain
    /// valid for serialized assets and protocol identifiers; these tests inspect display
    /// data only so a future forge cannot quietly put those identifiers back on screen.
    /// </summary>
    public sealed class BrandBibleTests
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";

        static readonly Regex LegacyPublicTerm = new Regex(
            @"\b(Tarsiege|Alpha|Beta|Flag|Capture|Ski|Skiing|Armor|Armour|Pack|" +
            @"Spinfusor|Chaingun|Inventory Station|Vehicle Station|Base Turret|" +
            @"Force Field|Shrike|Sparrow|Havoc|Player|Course)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [Test]
        public void ProductAndTeamsUseLockedBrandNames()
        {
            Assert.That(PlayerSettings.productName, Is.EqualTo("Let Gravity Wait"));
            Assert.That(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone),
                Is.EqualTo("com.uptuse.letgravitywait"));
            Assert.That(PlayerSettings.WSA.packageName, Is.EqualTo("LetGravityWait"));
            Assert.That(PlayerSettings.WSA.applicationDescription,
                Is.EqualTo("Let Gravity Wait"));
            Assert.That(TeamUtil.DisplayName(Team.Alpha), Is.EqualTo("Gale"));
            Assert.That(TeamUtil.DisplayName(Team.Beta), Is.EqualTo("Forge"));
        }

        [Test]
        public void CanonicalDataAssetsUseBrandBibleDisplayNames()
        {
            AssertDisplayNames<ArmorDefinition>("Data/Armors", new Dictionary<string, string>
            {
                { "Light", "Light — Kite" },
                { "Medium", "Medium — Roamer" },
                { "Heavy", "Heavy — Breaker" }
            });
            AssertDisplayNames<WeaponDefinition>("Data/Weapons", new Dictionary<string, string>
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
                { "HavocBomb", "Drop Bomb" }
            });
            AssertDisplayNames<PackDefinition>("Data/Packs", new Dictionary<string, string>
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
                { "SatchelPack", "Breach Charge" }
            });
            AssertDisplayNames<VehicleDefinition>("Data/Vehicles", new Dictionary<string, string>
            {
                { "Shrike", "Dart" },
                { "Sparrow", "Kestrel" },
                { "Havoc", "Rook" },
                { "R35", "Caravan R-35" }
            });
        }

        [Test]
        public void ShippingPrefabsUsePublicHealthNames()
        {
            var expected = new Dictionary<string, string>
            {
                { "Assets/Resources/Prefabs/Player/Player.prefab", "Rider" },
                { "Assets/Resources/Prefabs/Deployables/Dep_InvStation.prefab", "Field Cache" },
                { "Assets/Resources/Prefabs/Deployables/Dep_Turret.prefab", "Field Sentry" },
                { "Assets/Resources/Prefabs/Deployables/Dep_PulseSensor.prefab", "Pulse Beacon" },
                { "Assets/Resources/Prefabs/Deployables/Dep_MotionSensor.prefab", "Trip Sensor" },
                { "Assets/Resources/Prefabs/Deployables/Dep_Satchel.prefab", "Breach Charge" },
                { "Assets/Resources/Prefabs/Deployables/Dep_Mine.prefab", "Grip Mine" },
                { "Assets/Resources/Prefabs/BaseObjects/InventoryStation.prefab", "Armory" },
                { "Assets/Resources/Prefabs/BaseObjects/VehicleStation.prefab", "Hangar" },
                { "Assets/Resources/Prefabs/BaseObjects/BaseTurret.prefab", "Sentry" },
                { "Assets/Resources/Prefabs/BaseObjects/ForceField.prefab", "Field Gate" },
                { "Assets/Resources/Prefabs/Vehicles/Vehicle_Shrike.prefab", "Dart" },
                { "Assets/Resources/Prefabs/Vehicles/Vehicle_Sparrow.prefab", "Kestrel" },
                { "Assets/Resources/Prefabs/Vehicles/Vehicle_Havoc.prefab", "Rook" },
                { "Assets/Resources/Prefabs/Vehicles/Vehicle_R35.prefab", "Caravan R-35" }
            };

            foreach (KeyValuePair<string, string> row in expected)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(row.Key);
                Assert.That(prefab, Is.Not.Null, row.Key);
                Health health = prefab.GetComponent<Health>();
                Assert.That(health, Is.Not.Null, row.Key + " needs Health on its root.");
                Assert.That(health.displayName, Is.EqualTo(row.Value), row.Key);
            }
        }

        [Test]
        public void ShippingSceneDisplayFieldsContainNoLegacyPublicTerms()
        {
            var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            try
            {
                var waypointLabels = new HashSet<string>();
                var stationLabels = new HashSet<string>();
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Health health in root.GetComponentsInChildren<Health>(true))
                        AssertPublic(health.displayName, health.name + " Health.displayName");
                    foreach (Waypoint waypoint in root.GetComponentsInChildren<Waypoint>(true))
                    {
                        AssertPublic(waypoint.label, waypoint.name + " Waypoint.label");
                        waypointLabels.Add(waypoint.label);
                    }
                    foreach (BaseLabel station in root.GetComponentsInChildren<BaseLabel>(true))
                    {
                        AssertPublic(station.baseName, station.name + " BaseLabel.baseName");
                        stationLabels.Add(station.baseName);
                    }
                }

                Assert.That(waypointLabels, Does.Contain("Crown Relay"));
                Assert.That(waypointLabels, Does.Contain("Gale Key"));
                Assert.That(waypointLabels, Does.Contain("Forge Key"));
                Assert.That(waypointLabels, Does.Contain("Lines"));
                Assert.That(stationLabels, Does.Contain("Gale Station"));
                Assert.That(stationLabels, Does.Contain("Forge Station"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void LockedMenuAndLinesCopyRemainInSource()
        {
            string menu = Source("Runtime/UI/MenuScreen.cs");
            StringAssert.Contains("LET GRAVITY WAIT", menu);
            StringAssert.Contains("EVERY SURFACE IS MOVEMENT.", menu);
            StringAssert.Contains("DIVE.  DRIFT.  FLY.", menu);

            string hud = Source("Runtime/UI/HudScreen.cs");
            StringAssert.Contains("LINES {0:0.0}s", hud);
            StringAssert.Contains("LINES FINISHED", hud);
            StringAssert.DoesNotContain("COURSE {0:0.0}s", hud);
            StringAssert.Contains("LINES PB", Source("Runtime/Sandbox/Features/GhostRecorder.cs"));
            StringAssert.Contains("Lines reset", Source("Runtime/Sandbox/PracticeCourse.cs"));
        }

        [Test]
        public void GuidanceAndConnectionCopyUseRiderAndLinesVocabulary()
        {
            string guidance = Source("Runtime/Sandbox/Features/DemoDirector.cs");
            StringAssert.Contains("Reach the Lines.", guidance);
            StringAssert.DoesNotContain("Lines course", guidance);

            string ghost = Source("Runtime/Sandbox/Features/GhostRecorder.cs");
            StringAssert.Contains("\"Lines PB\"", ghost);
            StringAssert.DoesNotContain("Lines course PB", ghost);

            string refusals = Source("Runtime/UI/SessionRefusalText.cs");
            StringAssert.Contains("admitting Riders", refusals);
            StringAssert.Contains("new Riders", refusals);
            StringAssert.DoesNotContain("admitting players", refusals);
            StringAssert.DoesNotContain("new players", refusals);
        }

        [Test]
        public void ForgeRecipesCannotRestoreKnownLegacyDisplayNames()
        {
            string prefabForge = Source("Editor/Build/PrefabForge.cs");
            foreach (string forbidden in new[]
            {
                "\"Deployed Inventory Station\"", "\"Clamp Turret\"",
                "\"Deployed Pulse Sensor\"", "\"Motion Sensor\"",
                "\"Satchel Charge\"", "\"Mine\"", "\"Inventory Station\"",
                "\"Base Turret\"", "\"Force Field\"", "\"Vehicle Station\"",
                "health.displayName = \"Player\""
            })
                StringAssert.DoesNotContain(forbidden, prefabForge);

            foreach (string required in new[]
            {
                "\"Rider\"", "\"Field Cache\"", "\"Field Sentry\"",
                "\"Pulse Beacon\"", "\"Trip Sensor\"", "\"Breach Charge\"",
                "\"Grip Mine\"", "\"Armory\"", "\"Hangar\"", "\"Sentry\"",
                "\"Field Gate\"", "\"Dart\"", "\"Rook\""
            })
                StringAssert.Contains(required, prefabForge);
        }

        static void AssertDisplayNames<T>(string resourceFolder,
            Dictionary<string, string> expected) where T : ScriptableObject
        {
            foreach (KeyValuePair<string, string> row in expected)
            {
                T asset = Resources.Load<T>(resourceFolder + "/" + row.Key);
                Assert.That(asset, Is.Not.Null, resourceFolder + "/" + row.Key);
                string displayName = asset is ArmorDefinition armor ? armor.displayName :
                    asset is WeaponDefinition weapon ? weapon.displayName :
                    asset is PackDefinition pack ? pack.displayName :
                    asset is VehicleDefinition vehicle ? vehicle.displayName : null;
                Assert.That(displayName, Is.EqualTo(row.Value), row.Key);
                AssertPublic(displayName, row.Key + " displayName");
            }
        }

        static void AssertPublic(string value, string context)
        {
            Assert.That(value, Is.Not.Null.And.Not.Empty, context);
            Assert.That(LegacyPublicTerm.IsMatch(value), Is.False,
                context + " exposes legacy public terminology: " + value);
        }

        static string Source(string relativePath)
        {
            string path = Path.Combine(Application.dataPath, "Scripts", relativePath);
            Assert.That(File.Exists(path), Is.True, path);
            return File.ReadAllText(path);
        }
    }
}
