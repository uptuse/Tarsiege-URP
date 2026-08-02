using System;
using System.Collections.Generic;
using System.Text;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The sealed, versioned capture layout for one predicted avatar.
    /// </summary>
    public sealed class AvatarStateAdapterSet
    {
        public const int ExpectedAdapterCount = 7;

        readonly IComponentStateAdapter[] _adapters;
        readonly Component[] _components;

        public ComposedStateAdapterRegistry Registry { get; }
        public ulong LayoutFingerprint { get; }
        public IReadOnlyList<IComponentStateAdapter> Adapters => _adapters;
        public IReadOnlyList<Component> CapturedComponents => _components;

        AvatarStateAdapterSet(
            ComposedStateAdapterRegistry registry,
            IComponentStateAdapter[] adapters,
            Component[] components)
        {
            Registry = registry;
            _adapters = adapters;
            _components = components;
            LayoutFingerprint = ComputeLayoutFingerprint(adapters);
        }

        public static ComposedStateAdapterRegistry BuildRegistry(GameObject avatar) =>
            Build(avatar).Registry;

        public static AvatarStateAdapterSet Build(GameObject avatar)
        {
            if (avatar == null)
                throw new ArgumentNullException(nameof(avatar));

            AmmoTypeIds.ValidateTable();
            PackTypeIds.ValidateTable();
            WeaponTypeIds.ValidateTable();

            PlayerMotor motor = Require<PlayerMotor>(avatar);
            GroundProbe probe = Require<GroundProbe>(avatar);
            EnergyPool energy = Require<EnergyPool>(avatar);
            Health health = Require<Health>(avatar);
            WeaponController weapons = Require<WeaponController>(avatar);
            AmmoInventory ammo = Require<AmmoInventory>(avatar);
            PackController packs = Require<PackController>(avatar);

            var adapters = new IComponentStateAdapter[]
            {
                new PlayerMotorStateAdapter(motor),
                new GroundProbeStateAdapter(probe),
                new EnergyPoolStateAdapter(energy),
                new HealthStateAdapter(health),
                new WeaponControllerStateAdapter(weapons),
                new AmmoInventoryStateAdapter(ammo),
                new PackControllerStateAdapter(packs)
            };

            var components = new Component[]
            {
                motor, probe, energy, health, weapons, ammo, packs
            };

            var registry = new ComposedStateAdapterRegistry();
            for (int i = 0; i < adapters.Length; i++)
                registry.Register(adapters[i]);
            registry.Seal();

            if (registry.Count != ExpectedAdapterCount ||
                registry.Count != adapters.Length)
                throw new InvalidOperationException(
                    $"Avatar state layout sealed {registry.Count} adapters; " +
                    $"expected {ExpectedAdapterCount}.");

            StateValidationResult validation = registry.ValidateAll();
            if (!validation.IsValid)
                throw new InvalidOperationException(
                    $"Avatar '{avatar.name}' state failed validation: " +
                    validation.Code);

            return new AvatarStateAdapterSet(
                registry, adapters, components);
        }

        public void RequireCompatibleLayout(ulong fingerprint)
        {
            if (fingerprint != LayoutFingerprint)
                throw new InvalidOperationException(
                    $"Avatar capture layout mismatch: local " +
                    $"0x{LayoutFingerprint:x16}, capture " +
                    $"0x{fingerprint:x16}. {DescribeLayout()}");
        }

        public string DescribeLayout()
        {
            var text = new StringBuilder("layout: ");
            for (int i = 0; i < _adapters.Length; i++)
            {
                if (i > 0) text.Append(", ");
                text.Append(_components[i].GetType().Name)
                    .Append('#')
                    .Append(_adapters[i].ComponentType.Value)
                    .Append("/v")
                    .Append(_adapters[i].SchemaVersion);
            }
            return text.ToString();
        }

        static ulong ComputeLayoutFingerprint(
            IComponentStateAdapter[] adapters)
        {
            var ordered =
                new IComponentStateAdapter[adapters.Length];
            Array.Copy(adapters, ordered, adapters.Length);
            Array.Sort(
                ordered,
                (left, right) =>
                    left.ComponentType.CompareTo(right.ComponentType));

            var builder = new StateHashBuilder();
            builder.AppendUInt16(SimulationProtocol.Version);
            builder.AppendUInt32((uint)ordered.Length);
            for (int i = 0; i < ordered.Length; i++)
            {
                builder.AppendUInt32(
                    ordered[i].ComponentType.Value);
                builder.AppendUInt16(ordered[i].SchemaVersion);
            }
            return builder.Value;
        }

        static T Require<T>(GameObject avatar)
            where T : Component
        {
            T component = avatar.GetComponent<T>();
            if (component == null)
                throw new InvalidOperationException(
                    $"Avatar '{avatar.name}' has no " +
                    $"{typeof(T).Name}.");
            return component;
        }
    }
}
