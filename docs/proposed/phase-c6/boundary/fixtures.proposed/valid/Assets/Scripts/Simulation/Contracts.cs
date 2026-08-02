// Fixture simulation contracts — a REFERENCE ROOT, not a finding root.
//
// Deliberately miniature, and deliberately not a copy of Assets/Scripts/Simulation: it
// declares the five shapes SIM008/SIM009 bind to and nothing else. The rg gate owns the real
// Assets/Scripts/Simulation at zero tolerance (A2-001/A2-002), so this tree exists only to
// make IComponentStateAdapter and friends RESOLVE. Nothing under Assets/Scripts/Simulation is
// ever reported by the Roslyn gate — that split is what keeps the two gates from publishing
// two disagreeing counts of the same debt.
//
// Note there is no `using UnityEngine` anywhere in this fixture tree. SIM008 and SIM009 bind
// to Tarsiege source, not to Unity metadata, so the whole suite runs on a machine with no
// Unity installed. That is a property worth keeping: a self-test that only runs where the
// Editor is installed is a self-test that stops running.

using System;
using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public enum SimFieldClass : byte
    {
        SimState = 1,
        SimConfig = 2,
        DerivedCache = 3,
        TickScratch = 4,
        Presentation = 5
    }

    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class SimFieldAttribute : Attribute
    {
        public SimFieldClass Classification { get; }

        public SimFieldAttribute(SimFieldClass classification) =>
            Classification = classification;
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class SimStateOwnerAttribute : Attribute
    {
        public Type Component { get; }

        public SimStateOwnerAttribute(Type component) =>
            Component = component ?? throw new ArgumentNullException(nameof(component));
    }

    public readonly struct ComponentTypeId : IComparable<ComponentTypeId>
    {
        public readonly uint Value;
        public ComponentTypeId(uint value) => Value = value;
        public int CompareTo(ComponentTypeId other) => Value.CompareTo(other.Value);
    }

    public readonly struct StateValidationResult
    {
        public readonly bool IsValid;
        public readonly string Code;

        public StateValidationResult(bool isValid, string code)
        {
            IsValid = isValid;
            Code = code ?? string.Empty;
        }

        public static StateValidationResult Valid => new StateValidationResult(true, string.Empty);
    }

    public struct StateHashBuilder
    {
        [SimField(SimFieldClass.TickScratch)]
        ulong _value;

        public ulong Value => _value;

        public void AppendUInt32(uint value) => _value = unchecked(_value * 1099511628211UL ^ value);
        public void AppendUInt16(ushort value) => AppendUInt32(value);
        public void AppendSingle(float value) => AppendUInt32(unchecked((uint)BitConverter.SingleToInt32Bits(value)));
    }

    public interface IComponentStateAdapter
    {
        ComponentTypeId ComponentType { get; }
        ushort SchemaVersion { get; }

        byte[] Capture();
        void Restore(ReadOnlySpan<byte> state);
        void AppendExactState(ref StateHashBuilder builder);
        void AppendDiagnosticState(ref StateHashBuilder builder);
        StateValidationResult Validate();
    }

    public sealed class ComposedStateAdapterRegistry
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly List<IComponentStateAdapter> _adapters = new List<IComponentStateAdapter>();

        public int Count => _adapters.Count;

        public void Register(IComponentStateAdapter adapter) => _adapters.Add(adapter);

        public void Seal() =>
            _adapters.Sort((left, right) => left.ComponentType.CompareTo(right.ComponentType));
    }
}
