using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Manifest closure step 1: builds the production §C8 manifest from the frozen
    /// content the a2 inventory names. Canonical payloads only — quantized
    /// simulation-relevant fields in a FIXED ENCODER ORDER — never Unity YAML bytes.
    /// The field selection is the step-1b adversarial ruling (recorded in the handoff
    /// doc), which also fixed the keyspace: every ENTRY is keyed by the MANIFEST id
    /// space (`ContentManifestIds`, generated 1:1 from content-manifest.tsv), while
    /// protocol-table ids (WeaponTypeIds/PackTypeIds/AmmoTypeIds) bind INSIDE the
    /// payloads — so a protocol-table divergence still moves the hash, and the two id
    /// spaces cannot collide.
    ///
    /// <para>The map/collider revision row (6101) uses payload schema 3. It hashes
    /// permanent identity, world transform, every explicitly supported collider
    /// shape and source-geometry digest, gameplay layer/overrides, activation/contact
    /// properties, and physics-material identity/data from the generated
    /// <c>MapColliderRevision.g.cs</c> table. It fails closed on an empty, unsorted,
    /// unidentified, unsupported, or internally inconsistent table. Other D9
    /// residuals still prevent connection gating: registered network prefabs,
    /// player-component serialized tuning, and canonical initial population.</para>
    /// </summary>
    public static class CanonicalManifestSource
    {
        public const ushort NetworkPrefabPayloadSchemaVersion = 1;
        public const ushort MapColliderRevisionPayloadSchemaVersion = 3;
        public const ushort PayloadSchemaVersion = 1;

        const float MilliScale = 1000f;
        const float MicroScale = 1000000f;

        /// <summary>Production build: id maps from the generated TSV mirror.</summary>
        public static SimulationContentManifest Build() => Build(
            ContentManifestIds.Armor,
            ContentManifestIds.Weapon,
            ContentManifestIds.Pack,
            ContentManifestIds.Vehicle,
            ContentManifestIds.TurretBarrel);

        public static SimulationContentManifest Build(
            IReadOnlyDictionary<string, uint> armorIds,
            IReadOnlyDictionary<string, uint> weaponIds,
            IReadOnlyDictionary<string, uint> packIds,
            IReadOnlyDictionary<string, uint> vehicleIds,
            IReadOnlyDictionary<string, uint> barrelIds)
        {
            if (armorIds == null) throw new ArgumentNullException(nameof(armorIds));
            if (weaponIds == null) throw new ArgumentNullException(nameof(weaponIds));
            if (packIds == null) throw new ArgumentNullException(nameof(packIds));
            if (vehicleIds == null) throw new ArgumentNullException(nameof(vehicleIds));
            if (barrelIds == null) throw new ArgumentNullException(nameof(barrelIds));

            var entries = new List<SimulationContentEntry>();
            foreach (ArmorDefinition armor in LoadAllSorted<ArmorDefinition>(TarsiegePaths.ArmorDir))
                entries.Add(Entry(armorIds, armor.name, SimulationContentKind.Armor,
                    EncodeArmor(armor, weaponIds)));
            foreach (WeaponDefinition weapon in LoadAllWeapons())
                entries.Add(Entry(weaponIds, weapon.name, SimulationContentKind.Weapon,
                    EncodeWeapon(weapon)));
            foreach (PackDefinition pack in LoadAllSorted<PackDefinition>(TarsiegePaths.PackDir))
                entries.Add(Entry(packIds, pack.name, SimulationContentKind.Pack,
                    EncodePack(pack)));
            foreach (VehicleDefinition vehicle in LoadAllSorted<VehicleDefinition>(TarsiegePaths.VehicleDir))
                entries.Add(Entry(vehicleIds, vehicle.name, SimulationContentKind.Vehicle,
                    EncodeVehicle(vehicle)));
            foreach (TurretBarrelDef barrel in LoadAllSorted<TurretBarrelDef>(TarsiegePaths.TurretDir))
                entries.Add(Entry(barrelIds, barrel.name, SimulationContentKind.TurretBarrel,
                    EncodeBarrel(barrel, weaponIds)));

            entries.Add(new SimulationContentEntry(
                new StableContentId(ContentManifestIds.SettingsDynamicsManagerId),
                SimulationContentKind.PhysicsSettings,
                PayloadSchemaVersion,
                EncodePhysicsDynamics(
                    Physics.gravity,
                    Physics.defaultSolverIterations,
                    Physics.defaultSolverVelocityIterations,
                    Physics.bounceThreshold,
                    Physics.sleepThreshold,
                    Physics.defaultContactOffset)));
            entries.Add(new SimulationContentEntry(
                new StableContentId(ContentManifestIds.SettingsTimeManagerId),
                SimulationContentKind.PhysicsSettings,
                PayloadSchemaVersion,
                EncodeTimeSettings(Time.fixedDeltaTime, Time.maximumDeltaTime)));
            entries.Add(new SimulationContentEntry(
                new StableContentId(ContentManifestIds.MapRevisionId),
                SimulationContentKind.MapColliderRevision,
                MapColliderRevisionPayloadSchemaVersion,
                EncodeMapColliderRevision(MapColliderRevision.Entries())));

            NetworkPrefabRevisionEntry[] networkPrefabs = NetworkPrefabRevision.Entries();
            if (networkPrefabs == null ||
                networkPrefabs.Length != ContentManifestIds.NetworkPrefab.Count)
                throw new InvalidOperationException(
                    "Generated network-prefab rows do not match the registered inventory.");
            for (int i = 0; i < networkPrefabs.Length; i++)
            {
                NetworkPrefabRevisionEntry prefab = networkPrefabs[i];
                prefab.ValidateOrThrow();
                if (i > 0 &&
                    prefab.StableContentId <= networkPrefabs[i - 1].StableContentId)
                    throw new InvalidOperationException(
                        "Generated network-prefab rows are not strictly ID-ascending.");
                entries.Add(new SimulationContentEntry(
                    new StableContentId(prefab.StableContentId),
                    SimulationContentKind.NetworkPrefab,
                    NetworkPrefabPayloadSchemaVersion,
                    EncodeNetworkPrefab(prefab)));
            }

            // §C8 serializes in stable-ID order regardless of Resources enumeration.
            entries.Sort((left, right) => left.Id.Value.CompareTo(right.Id.Value));

            var builder = new SimulationContentManifestBuilder();
            for (int i = 0; i < entries.Count; i++) builder.Add(entries[i]);
            return builder.Build();
        }

        // ------------------------------------------------------------ per-kind codecs

        public static byte[] EncodeArmor(
            ArmorDefinition armor, IReadOnlyDictionary<string, uint> weaponIds)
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
            writer.Float(armor.runSpeed);
            writer.Float(armor.groundAccel);
            writer.Float(armor.airAccel);
            writer.Float(armor.skiFriction);
            writer.Float(armor.absoluteSpeedCap);
            writer.Float(armor.landingSoftCap);
            writer.Int(armor.weaponSlots);
            // diveEnergyDrain/groundFriction EXCLUDED: dead knobs (step-1b finding 4).

            // Server-side loadout legality (PlayerAvatar.AllowsWeapon): count, then
            // sorted MANIFEST weapon ids — order is not gameplay-meaningful.
            string[] forbidden = armor.forbiddenWeapons ?? Array.Empty<string>();
            var resolved = new uint[forbidden.Length];
            for (int i = 0; i < forbidden.Length; i++)
            {
                if (!weaponIds.TryGetValue(forbidden[i], out resolved[i]))
                    throw new InvalidOperationException(
                        $"Armor '{armor.name}' forbids unknown weapon '{forbidden[i]}'.");
            }
            Array.Sort(resolved);
            for (int i = 1; i < resolved.Length; i++)
                if (resolved[i] == resolved[i - 1])
                    throw new InvalidOperationException(
                        $"Armor '{armor.name}' forbids '{forbidden[0]}'-list duplicate id {resolved[i]}.");
            writer.UInt((uint)resolved.Length);
            for (int i = 0; i < resolved.Length; i++) writer.UInt(resolved[i]);
            return writer.ToArray();
        }

        public static byte[] EncodePack(PackDefinition pack)
        {
            StableContentId protocolId = RequirePackId(pack);
            var writer = new CanonicalWriter(1);
            writer.Byte((byte)pack.kind);
            writer.Float(pack.energyDrainPerSecond);
            writer.Int(pack.maxDeployed);
            writer.Byte((byte)pack.passiveEffect);
            writer.Float(pack.param1);
            writer.Float(pack.param2);
            // Protocol-table surface binds inside the payload (step-1b finding 5):
            writer.UInt(protocolId.Value);
            writer.Byte((byte)PackTypeIds.BehaviourOf(protocolId));
            // Deployable content link = the pack's own protocol id (C4 item-6 rule).
            writer.UInt(string.IsNullOrEmpty(pack.deployPrefabName) ? 0U : protocolId.Value);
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

        public static byte[] EncodeBarrel(
            TurretBarrelDef barrel, IReadOnlyDictionary<string, uint> weaponIds)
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

            if (barrel.projectile == null)
            {
                writer.UInt(0U); // TurretBrain null-tolerates a missing projectile.
            }
            else if (weaponIds.TryGetValue(barrel.projectile.name, out uint projectileId))
            {
                writer.UInt(projectileId);
            }
            else
            {
                throw new InvalidOperationException(
                    $"Barrel '{barrel.name}' fires unknown weapon '{barrel.projectile.name}'.");
            }
            return writer.ToArray();
        }

        public static byte[] EncodeWeapon(WeaponDefinition weapon)
        {
            byte classTag = weapon switch
            {
                ProjectileWeaponDef _ => 4,
                HitscanWeaponDef _ => 5,
                BeamWeaponDef _ => 6,
                DeployableWeaponDef _ => 7,
                _ => throw new InvalidOperationException(
                    $"Weapon '{weapon.name}' is an unencodable WeaponDefinition subclass.")
            };

            // The forge guarantees asset name == weaponId; the protocol id resolution
            // below is the exact call WeaponController uses at loadout binding.
            if (weapon.name != weapon.weaponId)
                throw new InvalidOperationException(
                    $"Weapon asset '{weapon.name}' has weaponId '{weapon.weaponId}'.");
            if (!WeaponTypeIds.TryFromLegacyWeaponId(weapon.weaponId, out StableContentId protocolId))
                throw new InvalidOperationException(
                    $"Weapon '{weapon.name}' has no registered protocol id.");

            uint ammoId = 0U;
            if (!string.IsNullOrEmpty(weapon.ammoType))
            {
                if (!AmmoTypeIds.TryFromLegacyToken(weapon.ammoType, out StableContentId ammo))
                    throw new InvalidOperationException(
                        $"Weapon '{weapon.name}' uses unknown ammo '{weapon.ammoType}'.");
                ammoId = ammo.Value;
            }

            var writer = new CanonicalWriter(classTag);
            writer.UInt(protocolId.Value);
            writer.Float(weapon.fireInterval);
            writer.Float(weapon.energyCostPerShot);
            writer.Float(weapon.inheritFactor);
            writer.UInt(ammoId);
            writer.Int(weapon.maxAmmo);
            writer.Int(weapon.ammoPerShot);

            switch (weapon)
            {
                case ProjectileWeaponDef projectile:
                    writer.Float(projectile.damage);
                    writer.Float(projectile.splashRadius);
                    writer.Float(projectile.impulseNs);
                    writer.Float(projectile.muzzleSpeed);
                    writer.Float(projectile.projectileGravity);
                    writer.Float(projectile.lifetime);
                    writer.Float(projectile.bounciness);
                    writer.Float(projectile.fuseSeconds);
                    writer.Float(projectile.projectileRadius);
                    writer.Float(projectile.bonusVsStructures);
                    writer.Float(projectile.homingTurnRate);
                    writer.Float(projectile.homingAccel);
                    writer.Float(projectile.maxSpeed);
                    writer.Int(projectile.bounces);
                    writer.Byte(projectile.sticky ? (byte)1 : (byte)0);
                    writer.Byte(projectile.automatic ? (byte)1 : (byte)0);
                    writer.Byte(projectile.homing ? (byte)1 : (byte)0);
                    writer.Byte((byte)projectile.damageType);
                    // projectilePrefabName EXCLUDED (composition; named residual).
                    break;
                case HitscanWeaponDef hitscan:
                    writer.Float(hitscan.damage);
                    writer.Float(hitscan.impulseNs);
                    writer.Float(hitscan.range);
                    writer.Float(hitscan.spinupSeconds);
                    writer.Float(hitscan.spreadDegrees);
                    writer.Float(hitscan.spreadBloomPerSecond);
                    writer.Float(hitscan.spreadDecayPerSecond);
                    writer.Float(hitscan.maxSpreadDegrees);
                    writer.Float(hitscan.minEnergyToFire);
                    writer.Int(hitscan.pelletCount);
                    writer.Byte((byte)hitscan.damageType);
                    writer.Byte(hitscan.automatic ? (byte)1 : (byte)0);
                    writer.Byte(hitscan.energyScaled ? (byte)1 : (byte)0);
                    writer.Byte(hitscan.backstab ? (byte)1 : (byte)0);
                    break;
                case BeamWeaponDef beam:
                    writer.Byte((byte)beam.mode);
                    writer.Float(beam.range);
                    writer.Float(beam.energyDrainPerSecond);
                    writer.Float(beam.beamRadius);
                    writer.Float(beam.healPerSecond);
                    writer.Float(beam.selfHealPerSecond);
                    writer.Float(beam.targetEnergyDrainPerSecond);
                    break;
                case DeployableWeaponDef deployable:
                    writer.Float(deployable.placeRange);
                    writer.Float(deployable.maxSlopeAngle);
                    writer.Float(deployable.clearanceRadius);
                    writer.Int(deployable.maxLive);
                    writer.UInt(string.IsNullOrEmpty(deployable.deployPrefabName)
                        ? 0U
                        : protocolId.Value);
                    break;
            }
            return writer.ToArray();
        }

        public static byte[] EncodePhysicsDynamics(
            Vector3 gravity,
            int solverIterations,
            int solverVelocityIterations,
            float bounceThreshold,
            float sleepThreshold,
            float defaultContactOffset)
        {
            var writer = new CanonicalWriter(8);
            writer.Float(gravity.x);
            writer.Float(gravity.y);
            writer.Float(gravity.z);
            writer.Int(solverIterations);
            writer.Int(solverVelocityIterations);
            writer.Float(bounceThreshold);
            writer.Float(sleepThreshold);
            writer.FloatMicro(defaultContactOffset);
            return writer.ToArray();
        }

        public static byte[] EncodeTimeSettings(float fixedDeltaTime, float maximumDeltaTime)
        {
            // Microseconds: milli would quantize 1/60 s to 17 ms and mask drift.
            var writer = new CanonicalWriter(9);
            writer.FloatMicro(fixedDeltaTime);
            writer.FloatMicro(maximumDeltaTime);
            return writer.ToArray();
        }

        /// <summary>
        /// D9 row 6101 schema 3 — canonical static collision plus initial population.
        ///
        /// <para>Encoding (tag 10, little-endian throughout, same
        /// <see cref="CanonicalWriter"/> as every other row):</para>
        /// <list type="number">
        /// <item>uint32 entry count</item>
        /// <item>per entry, ASCENDING by stable collider id: permanent identity/class;
        /// gameplay layer, activation/contact and layer-override properties; an
        /// explicitly tagged shape union; canonical mesh/terrain source-geometry
        /// SHA-256 where applicable; physics-material GUID identity and simulation
        /// values; then quantized world transform.</item>
        /// </list>
        /// <para>Position/scale use the same millimetre quantum as
        /// <c>SimulationEventPayloads</c>; rotation uses micro because a unit
        /// quaternion component spans [-1,1] and a millimetre quantum there would be
        /// ~0.06° of slop — coarse enough to hide a real map edit. Quaternion sign is
        /// canonicalized (w &lt; 0 negates all four) because q and -q are the same
        /// rotation and must not produce two hashes.</para>
        /// <para>Mesh geometry is source vertices/topology/indices, never a cooked
        /// PhysX blob. Terrain geometry is source heights/holes/size. Presentation
        /// names, normals, UVs, and the generated table's <c>SourceScene</c> string
        /// are deliberately excluded.</para>
        /// </summary>
        public static byte[] EncodeMapColliderRevision(
            IReadOnlyList<MapColliderRevisionEntry> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            if (entries.Count == 0)
                throw new InvalidOperationException(
                    "The map collider revision is empty; a map with no authored " +
                    "collider identity may not hash as a valid revision.");

            var writer = new CanonicalWriter(10);
            writer.UInt((uint)entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                MapColliderRevisionEntry entry = entries[i];
                entry.ValidateOrThrow();
                if (i > 0 && entry.StableColliderId <= entries[i - 1].StableColliderId)
                    throw new InvalidOperationException(
                        "Map collider revision entries must be strictly ascending by " +
                        $"stable collider id; entry {i} is {entry.StableColliderId} " +
                        $"after {entries[i - 1].StableColliderId}.");

                writer.UInt(entry.StableColliderId);
                writer.Byte(entry.ColliderClass);
                writer.Int(entry.GameplayLayer);
                writer.Bool(entry.GameObjectActiveInHierarchy);
                writer.Bool(entry.ColliderEnabled);
                writer.Bool(entry.IsTrigger);
                writer.Bool(entry.ProvidesContacts);
                writer.Bool(entry.HasModifiableContacts);
                writer.Int(entry.ContactOffsetMicro);
                writer.UInt(entry.IncludeLayers);
                writer.UInt(entry.ExcludeLayers);
                writer.Int(entry.LayerOverridePriority);

                MapColliderShapeData shape = entry.Shape;
                writer.Byte((byte)shape.Kind);
                writer.Int(shape.CenterXMillimetres);
                writer.Int(shape.CenterYMillimetres);
                writer.Int(shape.CenterZMillimetres);
                writer.Int(shape.SizeXMillimetres);
                writer.Int(shape.SizeYMillimetres);
                writer.Int(shape.SizeZMillimetres);
                writer.Int(shape.RadiusMillimetres);
                writer.Int(shape.HeightMillimetres);
                writer.Byte(shape.CapsuleDirection);
                writer.Bool(shape.Convex);
                writer.Int(shape.CookingOptions);
                writer.ULong(shape.GeometryDigest.A);
                writer.ULong(shape.GeometryDigest.B);
                writer.ULong(shape.GeometryDigest.C);
                writer.ULong(shape.GeometryDigest.D);

                MapPhysicsMaterialData material = entry.PhysicsMaterial;
                writer.Bool(material.IsAssigned);
                writer.ULong(material.IdentityA);
                writer.ULong(material.IdentityB);
                writer.Int(material.DynamicFrictionMicro);
                writer.Int(material.StaticFrictionMicro);
                writer.Int(material.BouncinessMicro);
                writer.Byte(material.FrictionCombine);
                writer.Byte(material.BounceCombine);

                writer.Int(entry.PositionXMillimetres);
                writer.Int(entry.PositionYMillimetres);
                writer.Int(entry.PositionZMillimetres);
                writer.Int(entry.RotationXMicro);
                writer.Int(entry.RotationYMicro);
                writer.Int(entry.RotationZMicro);
                writer.Int(entry.RotationWMicro);
                writer.Int(entry.ScaleXMillimetres);
                writer.Int(entry.ScaleYMillimetres);
                writer.Int(entry.ScaleZMillimetres);
            }
            MapInitialPopulationRevisionEntry population =
                MapInitialPopulationRevision.Entry();
            population.ValidateOrThrow();
            writer.Int(population.EntityCount);
            writer.ULong(population.CanonicalDigest.A);
            writer.ULong(population.CanonicalDigest.B);
            writer.ULong(population.CanonicalDigest.C);
            writer.ULong(population.CanonicalDigest.D);
            return writer.ToArray();
        }

        // ----------------------------------------------------------------- internals


        static List<WeaponDefinition> LoadAllWeapons()
        {
            // Turret shot weapons live beside the barrels in TurretDir.
            var weapons = new List<WeaponDefinition>(
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir));
            weapons.AddRange(Resources.LoadAll<WeaponDefinition>(TarsiegePaths.TurretDir));
            weapons.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
            return weapons;
        }

        static List<T> LoadAllSorted<T>(string dir) where T : UnityEngine.Object
        {
            var assets = new List<T>(Resources.LoadAll<T>(dir));
            assets.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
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
                    $"{kind} asset '{assetName}' has no manifest id; the canonical " +
                    "manifest fails closed on identity gaps.");
            return new SimulationContentEntry(
                new StableContentId(id), kind, PayloadSchemaVersion, payload);
        }

        static StableContentId RequirePackId(PackDefinition pack)
        {
            if (!PackTypeIds.TryFromLegacyPackId(pack.packId, out StableContentId id))
                throw new InvalidOperationException(
                    $"Pack '{pack.name}' has no registered protocol id.");
            return id;
        }

        /// <summary>
        /// Fixed little-endian encoding: kind/class tag byte, then fields in the
        /// encoder's fixed order; floats quantized (milli by default, micro where
        /// ruled) as int32 so the same asset hashes identically on every machine.
        /// </summary>
        struct CanonicalWriter
        {
            readonly List<byte> _bytes;

            public CanonicalWriter(byte tag)
            {
                _bytes = new List<byte>(96);
                _bytes.Add(tag);
            }

            public void Bool(bool value) => Byte(value ? (byte)1 : (byte)0);

            public void ULong(ulong value)
            {
                UInt((uint)value);
                UInt((uint)(value >> 32));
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

            public void Float(float value) => Quantized(value, MilliScale);

            public void FloatMicro(float value) => Quantized(value, MicroScale);

            void Quantized(float value, float scale)
            {
                if (!SimStateBytes.IsFinite(value))
                    throw new InvalidOperationException(
                        "A canonical content field must be finite.");
                double scaled = Math.Round(value * (double)scale);
                if (scaled > int.MaxValue || scaled < int.MinValue)
                    throw new InvalidOperationException(
                        "A canonical content field overflows quantization.");
                Int((int)scaled);
            }

            public byte[] ToArray() => _bytes.ToArray();
        }
        public static byte[] EncodeNetworkPrefab(NetworkPrefabRevisionEntry entry)
        {
            entry.ValidateOrThrow();
            var writer = new CanonicalWriter(11);
            writer.UInt(entry.StableContentId);
            writer.ULong(entry.CanonicalDigest.A);
            writer.ULong(entry.CanonicalDigest.B);
            writer.ULong(entry.CanonicalDigest.C);
            writer.ULong(entry.CanonicalDigest.D);
            return writer.ToArray();
        }
}
}
