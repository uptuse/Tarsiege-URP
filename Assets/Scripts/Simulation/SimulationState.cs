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
        public static StateValidationResult Invalid(string code) =>
            new StateValidationResult(false, code);
    }

    public struct StateHashBuilder
    {
        const ulong OffsetBasis = 14695981039346656037UL;
        const ulong Prime = 1099511628211UL;

        [SimField(SimFieldClass.TickScratch)]
        ulong _value;
        [SimField(SimFieldClass.TickScratch)]
        bool _started;

        public ulong Value => _started ? _value : OffsetBasis;

        public void AppendByte(byte value)
        {
            if (!_started)
            {
                _value = OffsetBasis;
                _started = true;
            }

            unchecked
            {
                _value ^= value;
                _value *= Prime;
            }
        }

        public void AppendBytes(ReadOnlySpan<byte> values)
        {
            for (int i = 0; i < values.Length; i++) AppendByte(values[i]);
        }

        public void AppendUInt16(ushort value)
        {
            AppendByte((byte)value);
            AppendByte((byte)(value >> 8));
        }

        public void AppendUInt32(uint value)
        {
            AppendByte((byte)value);
            AppendByte((byte)(value >> 8));
            AppendByte((byte)(value >> 16));
            AppendByte((byte)(value >> 24));
        }

        public void AppendUInt64(ulong value)
        {
            AppendUInt32((uint)value);
            AppendUInt32((uint)(value >> 32));
        }

        public void AppendInt32(int value) => AppendUInt32(unchecked((uint)value));
        public void AppendInt64(long value) => AppendUInt64(unchecked((ulong)value));
        public void AppendSingle(float value) => AppendInt32(BitConverter.SingleToInt32Bits(value));
        public void AppendDouble(double value) => AppendInt64(BitConverter.DoubleToInt64Bits(value));

        public void AppendQuantized(float value, float quantum)
        {
            if (!(quantum > 0f) || float.IsNaN(quantum) || float.IsInfinity(quantum))
                throw new ArgumentOutOfRangeException(nameof(quantum));
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));

            double scaled = value / quantum;
            long quantized = scaled >= 0.0
                ? (long)Math.Floor(scaled + 0.5)
                : (long)Math.Ceiling(scaled - 0.5);
            AppendInt64(quantized);
        }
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
        [SimField(SimFieldClass.SimConfig)]
        readonly HashSet<uint> _ids = new HashSet<uint>();
        [SimField(SimFieldClass.SimConfig)]
        bool _sealed;

        public int Count => _adapters.Count;
        public bool IsSealed => _sealed;

        public void Register(IComponentStateAdapter adapter)
        {
            if (adapter == null) throw new ArgumentNullException(nameof(adapter));
            if (_sealed) throw new InvalidOperationException("The state adapter registry is sealed.");
            if (adapter.SchemaVersion == 0)
                throw new ArgumentException("State adapter schema version zero is reserved.", nameof(adapter));
            if (!_ids.Add(adapter.ComponentType.Value))
                throw new InvalidOperationException(
                    $"Duplicate component state adapter ID {adapter.ComponentType.Value}.");

            _adapters.Add(adapter);
        }

        public void Seal()
        {
            if (_sealed) return;
            _adapters.Sort((left, right) => left.ComponentType.CompareTo(right.ComponentType));
            _sealed = true;
        }

        public ulong ExactStateHash()
        {
            EnsureSealed();
            var builder = new StateHashBuilder();
            for (int i = 0; i < _adapters.Count; i++)
            {
                IComponentStateAdapter adapter = _adapters[i];
                builder.AppendUInt32(adapter.ComponentType.Value);
                builder.AppendUInt16(adapter.SchemaVersion);
                adapter.AppendExactState(ref builder);
            }
            return builder.Value;
        }

        public ulong DiagnosticStateDigest()
        {
            EnsureSealed();
            var builder = new StateHashBuilder();
            for (int i = 0; i < _adapters.Count; i++)
            {
                IComponentStateAdapter adapter = _adapters[i];
                builder.AppendUInt32(adapter.ComponentType.Value);
                builder.AppendUInt16(adapter.SchemaVersion);
                adapter.AppendDiagnosticState(ref builder);
            }
            return builder.Value;
        }

        public byte[][] CaptureAll()
        {
            EnsureSealed();
            var result = new byte[_adapters.Count][];
            for (int i = 0; i < _adapters.Count; i++)
                result[i] = _adapters[i].Capture();
            return result;
        }

        public void RestoreAll(IReadOnlyList<byte[]> captured)
        {
            EnsureSealed();
            if (captured == null) throw new ArgumentNullException(nameof(captured));
            if (captured.Count != _adapters.Count)
                throw new ArgumentException("Captured state count does not match the adapter registry.", nameof(captured));

            for (int i = 0; i < _adapters.Count; i++)
                _adapters[i].Restore(captured[i]);
        }

        public StateValidationResult ValidateAll()
        {
            EnsureSealed();
            for (int i = 0; i < _adapters.Count; i++)
            {
                StateValidationResult result = _adapters[i].Validate();
                if (!result.IsValid) return result;
            }
            return StateValidationResult.Valid;
        }

        void EnsureSealed()
        {
            if (!_sealed)
                throw new InvalidOperationException("Seal the state adapter registry before use.");
        }
    }
}
