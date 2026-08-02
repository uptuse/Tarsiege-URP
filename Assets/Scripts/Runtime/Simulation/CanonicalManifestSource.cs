using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Manifest closure step 1: builds the production §C8 manifest from the frozen
    /// content the a2 inventory names. Canonical payloads only — stable IDs plus
    /// quantized simulation-relevant fields in fixed declaration order — never Unity
    /// YAML bytes. The per-kind field selection follows the handoff table and is
    /// [AR]-pending: nothing may BIND a hash produced here until that review rules.
    ///
    /// <para>Kinds this source cannot yet encode (Weapon via the weapon_spec SSOT,
    /// PhysicsSettings, MapColliderRevision) are absent by name, and the coverage
    /// test pins exactly which ids are present — a partial manifest cannot silently
    /// masquerade as the canonical one.</para>
    ///
    /// <para>Armor/vehicle/barrel stable IDs have no Simulation-side table yet
    /// (adding one is a protocol event); callers inject the id maps, keyed by asset
    /// name, mirroring the frozen TSV rows. Any gap fails closed. Two content LINKS
    /// are excluded pending the same review, because name→stable-id resolution for
    /// them is not yet frozen: Armor.forbiddenWeapons and TurretBarrelDef.projectile.
    /// Both are gameplay-relevant and MUST join the payload before the hash ships —
    /// recorded in the handoff map as step 1b.</para>
    /// </summary>
    public static class CanonicalManifestSource
    {
        public const ushort PayloadSchemaVersion = 1;

        const float MilliScale = 1000f;

        public static SimulationContentManifest Build(
            IReadOnlyDictionary<string, uint> armorIds,
            IReadOnlyDictionary<string, uint> vehicleIds,
            IReadOnlyDictionary<string, uint> barrelIds)
        {
            if (armorIds == null) throw new ArgumentNullException(nameof(armorIds));
            if (vehicleIds == null) throw new ArgumentNullException(nameof(vehicleIds));
            if (barrelIds == null) throw new ArgumentNullException(nameof(barrelIds));

            var entries = new List<SimulationContentEntry>();
            foreach (ArmorDefinition armor in LoadAllSorted<ArmorDefinition>("Data/Armors/"))
                entries.Add(Entry(armorIds, armor.name, SimulationContentKind.Armor,
                    EncodeArmor(armor)));
            foreach (PackDefinition pack in LoadAllSorted<PackDefinition>(TarsiegePaths.PackDir))
                entries.Add(new SimulationContentEntry(
                    RequirePackId(pack), SimulationContentKind.Pack,
                    PayloadSchemaVersion, EncodePack(pack)));
            foreach (VehicleDefinition vehicle in LoadAllSorted<VehicleDefinition>("Data/Vehicles/"))
                entries.Add(Entry(vehicleIds, vehicle.name, SimulationContentKind.Vehicle,
                    EncodeVehicle(vehicle)));
            foreach (TurretBarrelDef barrel in LoadAllSorted<TurretBarrelDef>("Data/Turrets/"))
                entries.Add(Entry(barrelIds, barrel.name, SimulationContentKind.TurretBarrel,
                    EncodeBarrel(barrel)));

            // Stable-id order regardless of Resources enumeration order: the §C8
            // contract serializes "in stable-ID order".
            entries.Sort((left, right) => left.Id.Value.CompareTo(right.Id.Value));

            var builder = new SimulationContentManifestBuilder();
            for (int i = 0; i < entries.Count; i++) builder.Add(entries[i]);
            return builder.Build();
        }

        // ------------------------------------------------------------ per-kind codecs

        public static byte[] EncodeArmor(ArmorDefinition armor)
        {
            var writer = new CanonicalWriter(0);
            writer.Float(armor.mass);
            writer.Float(armor.maxHealth);
            writer.Float(armor.capsuleRadius);
            writer.Float(armor.capsuleHeight);
            writer.Float(armor.eyeHeight);
            writer.Float(armor.stepOffset);
            writer.Float(armor.energyCapacity);
            writer.Float(armor.energyRegen);
            writer.Float(armor.jetThrust);
            writer.Float(armor.jetEnergyDrain);
            writer.Float(armor.jetDirectionalFactor);
            writer.Float(armor.diveEnergyDrain);
            writer.Float(armor.runSpeed);
            writer.Float(armor.groundAccel);
            writer.Float(armor.groundFriction);
            writer.Float(armor.airAccel);
            writer.Float(armor.skiFriction);
            writer.Float(armor.absoluteSpeedCap);
            writer.Float(armor.landingSoftCap);
            writer.Int(armor.weaponSlots);
            // forbiddenWeapons EXCLUDED pending [AR] name→stable-id resolution (1b).
            return writer.ToArray();
        }

        public static byte[] EncodePack(PackDefinition pack)
        {
            var writer = new CanonicalWriter(1);
            writer.Byte((byte)pack.kind);
            writer.Float(pack.energyDrainPerSecond);
            writer.Int(pack.maxDeployed);
            writer.Byte((byte)pack.passiveEffect);
            writer.Float(pack.param1);
            writer.Float(pack.param2);
            // Deployable content link = the pack's OWN stable id (C4 item-6 rule), so
            // the string prefab name stays out of the hash by construction.
            writer.UInt(string.IsNullOrEmpty(pack.deployPrefabName)
                ? 0U
                : RequirePackId(pack).Value);
            return writer.ToArray();
        }

        public static byte[] EncodeVehicle(VehicleDefinition vehicle)
        {
            var writer = new CanonicalWriter(2);
            writer.Float(vehicle.maxHealth);
            writer.Float(vehicle.mass);
            writer.Float(vehicle.maxSpeed);
            writer.Float(vehicle.boostMaxSpeed);
            writer.Float(vehicle.thrustAccel);
            writer.Float(vehicle.strafeFactor);
            writer.Float(vehicle.vertUpAccel);
            writer.Float(vehicle.vertDownAccel);
            writer.Float(vehicle.boostAccel);
            writer.Float(vehicle.boostEnergyPerSecond);
            writer.Float(vehicle.energyCapacity);
            writer.Float(vehicle.energyRegen);
            writer.Float(vehicle.pitchYawSpeed);
            writer.Float(vehicle.maxBank);
            writer.Float(vehicle.hoverAssistFullHeight);
            writer.Float(vehicle.hoverAssistFadeHeight);
            writer.Int(vehicle.flares);
            writer.Float(vehicle.flareCooldown);
            writer.Float(vehicle.crashDamageK);
            writer.Float(vehicle.crashMinSpeed);
            writer.Float(vehicle.explosionDamage);
            writer.Float(vehicle.explosionRadius);
            return writer.ToArray();
        }

        public static byte[] EncodeBarrel(TurretBarrelDef barrel)
        {
            var writer = new CanonicalWriter(3);
            writer.Float(barrel.range);
            writer.Float(barrel.minRange);
            writer.Float(barrel.fireInterval);
            writer.Float(barrel.energyPerShot);
            writer.Float(barrel.traverseYawSpeed);
            writer.Float(barrel.pitchSpeed);
            writer.Float(barrel.minPitch);
            writer.Float(barrel.maxPitch);
            writer.Float(barrel.aimToleranceDegrees);
            writer.Byte((byte)barrel.preference);
            writer.Float(barrel.preferenceMultiplier);
            writer.Byte(barrel.useBallisticArc ? (byte)1 : (byte)0);
            // projectile link EXCLUDED pending [AR] name→stable-id resolution (1b).
            return writer.ToArray();
        }

        // ----------------------------------------------------------------- internals

        static List<T> LoadAllSorted<T>(string dir) where T : UnityEngine.Object
        {
            var assets = new List<T>(Resources.LoadAll<T>(dir));
            assets.Sort((left, right) =>
                string.CompareOrdinal(left.name, right.name));
            return assets;
        }

        static SimulationContentEntry Entry(
            IReadOnlyDictionary<string, uint> ids,
            string assetName,
            SimulationContentKind kind,
            byte[] payload)
        {
            if (!ids.TryGetValue(assetName, out uint id) || id == 0U)
                throw new InvalidOperationException(
                    $"{kind} asset '{assetName}' has no injected stable id; the " +
                    "canonical manifest fails closed on identity gaps.");
            return new SimulationContentEntry(
                new StableContentId(id), kind, PayloadSchemaVersion, payload);
        }

        static StableContentId RequirePackId(PackDefinition pack)
        {
            if (!PackTypeIds.TryFromLegacyPackId(pack.packId, out StableContentId id))
                throw new InvalidOperationException(
                    $"Pack '{pack.name}' has no registered StableContentId.");
            return id;
        }

        /// <summary>
        /// Fixed little-endian encoding: kind tag byte, then fields in declaration
        /// order; floats quantized to milli-units as int32 so the same asset hashes
        /// identically on every machine.
        /// </summary>
        struct CanonicalWriter
        {
            readonly List<byte> _bytes;

            public CanonicalWriter(byte kindTag)
            {
                _bytes = new List<byte>(64);
                _bytes.Add(kindTag);
            }

            public void Byte(byte value) => _bytes.Add(value);

            public void Int(int value) => UInt(unchecked((uint)value));

            public void UInt(uint value)
            {
                _bytes.Add((byte)value);
                _bytes.Add((byte)(value >> 8));
                _bytes.Add((byte)(value >> 16));
                _bytes.Add((byte)(value >> 24));
            }

            public void Float(float value)
            {
                if (!SimStateBytes.IsFinite(value))
                    throw new InvalidOperationException(
                        "A canonical content field must be finite.");
                double scaled = Math.Round(value * (double)MilliScale);
                if (scaled > int.MaxValue || scaled < int.MinValue)
                    throw new InvalidOperationException(
                        "A canonical content field overflows milli-quantization.");
                Int((int)scaled);
            }

            public byte[] ToArray() => _bytes.ToArray();
        }
    }
}
