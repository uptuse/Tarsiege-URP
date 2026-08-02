using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Manifest closure step 1: the canonical manifest MECHANISM. These pin the
    /// §C8 properties — determinism, exact inventory coverage, presentation-field
    /// immunity, gameplay-field sensitivity, fail-closed identity — without binding
    /// the produced hash anywhere (that waits for the [AR] field-selection review).
    /// Id maps mirror the frozen a2 content-manifest.tsv rows by asset name.
    /// </summary>
    [TestFixture]
    public sealed class C4CanonicalManifestTests
    {
        static Dictionary<string, uint> ArmorIds() => new Dictionary<string, uint>
        {
            { "Heavy", 1001U }, { "Light", 1002U }, { "Medium", 1003U }
        };

        static Dictionary<string, uint> VehicleIds() => new Dictionary<string, uint>
        {
            { "Havoc", 4001U }, { "Shrike", 4002U }, { "R35", 4003U }, { "Sparrow", 4004U }
        };

        static Dictionary<string, uint> BarrelIds() => new Dictionary<string, uint>
        {
            { "AABarrel", 5001U }, { "ClampBarrel", 5002U }, { "MissileBarrel", 5003U },
            { "MortarBarrel", 5004U }, { "PlasmaBarrel", 5005U }
        };

        static SimulationContentManifest Build() =>
            CanonicalManifestSource.Build(ArmorIds(), VehicleIds(), BarrelIds());

        [Test]
        public void BuildIsDeterministic()
        {
            SimulationContentManifest first = Build();
            SimulationContentManifest second = Build();
            Assert.That(first.Entries.Count, Is.GreaterThan(0), "empty manifest");
            Assert.That(second.Hash, Is.EqualTo(first.Hash),
                "two builds over the same frozen content must hash identically");
        }

        [Test]
        public void CoverageMatchesTheFrozenInventory()
        {
            SimulationContentManifest manifest = Build();
            var ids = new HashSet<uint>();
            foreach (SimulationContentEntry entry in manifest.Entries)
                ids.Add(entry.Id.Value);

            foreach (uint id in ArmorIds().Values)
                Assert.That(ids.Contains(id), $"armor {id} missing");
            foreach (uint id in VehicleIds().Values)
                Assert.That(ids.Contains(id), $"vehicle {id} missing");
            foreach (uint id in BarrelIds().Values)
                Assert.That(ids.Contains(id), $"barrel {id} missing");
            // Every pack in Resources must be present via its own stable id.
            foreach (PackDefinition pack in Resources.LoadAll<PackDefinition>(TarsiegePaths.PackDir))
            {
                Assert.That(PackTypeIds.TryFromLegacyPackId(pack.packId, out StableContentId pid),
                    Is.True, pack.name);
                Assert.That(ids.Contains(pid.Value), $"pack {pack.name} missing");
            }
        }

        [Test]
        public void PresentationFieldsDoNotMoveTheEncoding()
        {
            ArmorDefinition armor = Resources.LoadAll<ArmorDefinition>("Data/Armors/")[0];
            ArmorDefinition copy = UnityEngine.Object.Instantiate(armor);
            try
            {
                copy.displayName = "Totally Different Display Name";
                Assert.That(
                    CanonicalManifestSource.EncodeArmor(copy),
                    Is.EqualTo(CanonicalManifestSource.EncodeArmor(armor)),
                    "displayName is presentation and must not enter the §C8 payload");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void GameplayFieldsMoveTheEncoding()
        {
            ArmorDefinition armor = Resources.LoadAll<ArmorDefinition>("Data/Armors/")[0];
            ArmorDefinition copy = UnityEngine.Object.Instantiate(armor);
            try
            {
                copy.mass += 1f;
                Assert.That(
                    CanonicalManifestSource.EncodeArmor(copy),
                    Is.Not.EqualTo(CanonicalManifestSource.EncodeArmor(armor)),
                    "a gameplay tuning change must be a compatibility change");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void MissingIdentityFailsClosed()
        {
            Assert.Throws<InvalidOperationException>(() =>
                CanonicalManifestSource.Build(
                    new Dictionary<string, uint>(), VehicleIds(), BarrelIds()));
            Assert.Throws<ArgumentNullException>(() =>
                CanonicalManifestSource.Build(null, VehicleIds(), BarrelIds()));
        }
    }
}
