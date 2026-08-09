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

    /// <summary>
    /// One component-level disagreement: which component, and the typed digest each side
    /// observed for it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// §C13 requires every correction and rejection to carry a machine-readable reason, and
    /// names <i>"state-hash mismatch <b>by component</b>"</i> first in the list. The code is
    /// <see cref="SimDiagnosticCode.StateHashMismatchByComponent"/>, which has existed since
    /// D-0 with a registered wire string and — until this type — no emitter at all. Nothing
    /// new is appended to the diagnostic vocabulary here; the set is fixed (D-3 OQ-6).
    /// </para>
    /// <para>
    /// This is not a protocol type: it never crosses the wire, it carries no schema version,
    /// and it is not in <c>config.tsv</c>'s governed-struct table. It is the shape a report
    /// takes on its way to a log line.
    /// </para>
    /// </remarks>
    public readonly struct ComponentDivergence
    {
        /// <summary>Index into the sealed schedule order — see <c>ComposedStateAdapterRegistry.ComponentTypes</c>.</summary>
        public readonly int Index;

        /// <summary>The component that disagreed.</summary>
        public readonly ComponentTypeId Component;

        /// <summary>The schema version this side holds for that component.</summary>
        public readonly ushort SchemaVersion;

        /// <summary>The digest this side computed.</summary>
        public readonly ulong Expected;

        /// <summary>The digest the other side reported.</summary>
        public readonly ulong Observed;

        public ComponentDivergence(
            int index, ComponentTypeId component, ushort schemaVersion,
            ulong expected, ulong observed)
        {
            Index = index;
            Component = component;
            SchemaVersion = schemaVersion;
            Expected = expected;
            Observed = observed;
        }

        /// <summary>The §C13 reason code. Reused, never appended to.</summary>
        public SimDiagnosticCode Code => SimDiagnosticCode.StateHashMismatchByComponent;

        public override string ToString() =>
            "component=" + Component.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " schema=" + SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " index=" + Index.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " expected=0x" + Expected.ToString("x16", System.Globalization.CultureInfo.InvariantCulture) +
            " observed=0x" + Observed.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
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

        /// <summary>
        /// The sealed component identities, in schedule order — the key every per-component
        /// number below is aligned to.
        /// </summary>
        /// <remarks>
        /// <see cref="Seal"/> sorts by <see cref="ComponentTypeId"/>, so this order is a
        /// property two independently-built registries already share. That is what makes an
        /// index comparison between two processes meaningful at all.
        /// </remarks>
        public ComponentTypeId[] ComponentTypes()
        {
            EnsureSealed();
            var ids = new ComponentTypeId[_adapters.Count];
            for (int i = 0; i < _adapters.Count; i++)
                ids[i] = _adapters[i].ComponentType;
            return ids;
        }

        /// <summary>
        /// The diagnostic digest of each component on its own, aligned with
        /// <see cref="ComponentTypes"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// §C6: diagnostics report <i>"the first differing component and its typed error
        /// values", not merely that a hash differed — "a bare mismatch is undiagnosable at
        /// 60 Hz"</i>. <see cref="DiagnosticStateDigest"/> folds every component into one
        /// number, which answers "did anything differ" and nothing else. This answers
        /// "which one".
        /// </para>
        /// <para>
        /// Each element is salted with the component id and schema version exactly as the
        /// aggregate salts them, so a component whose bytes are identical but whose schema
        /// moved still reads as different — the aggregate would have said so too, and a
        /// per-component view that disagreed with the aggregate would be worse than none.
        /// </para>
        /// </remarks>
        public ulong[] PerComponentDiagnosticDigests()
        {
            EnsureSealed();
            var digests = new ulong[_adapters.Count];
            for (int i = 0; i < _adapters.Count; i++)
            {
                IComponentStateAdapter adapter = _adapters[i];
                var builder = new StateHashBuilder();
                builder.AppendUInt32(adapter.ComponentType.Value);
                builder.AppendUInt16(adapter.SchemaVersion);
                adapter.AppendDiagnosticState(ref builder);
                digests[i] = builder.Value;
            }
            return digests;
        }

        /// <summary>
        /// The bit-exact hash of each component on its own, aligned with
        /// <see cref="ComponentTypes"/> — the per-component view of
        /// <see cref="ExactStateHash"/>.
        /// </summary>
        /// <remarks>
        /// Both views are needed and they answer different questions. The diagnostic digest is
        /// quantized to each field's comparison band (§C6), so ordinary sub-tolerance PhysX
        /// drift does not read as a mismatch — which is what makes it the right instrument for
        /// comparing two processes. That same quantization means a component can differ in its
        /// low bits while every diagnostic digest agrees, and when the aggregate exact hash
        /// says "these runs are not identical" while every diagnostic digest says "and it does
        /// not matter", this is the number that says WHICH component drifted. Reporting only
        /// one of the two turns the most common outcome into an unexplained contradiction.
        /// </remarks>
        public ulong[] PerComponentExactDigests()
        {
            EnsureSealed();
            var digests = new ulong[_adapters.Count];
            for (int i = 0; i < _adapters.Count; i++)
            {
                IComponentStateAdapter adapter = _adapters[i];
                var builder = new StateHashBuilder();
                builder.AppendUInt32(adapter.ComponentType.Value);
                builder.AppendUInt16(adapter.SchemaVersion);
                adapter.AppendExactState(ref builder);
                digests[i] = builder.Value;
            }
            return digests;
        }

        /// <summary>
        /// Names the first component whose diagnostic digest disagrees with
        /// <paramref name="observed"/>, with the typed values on both sides.
        /// </summary>
        /// <param name="observed">
        /// The other side's per-component digests, produced by
        /// <see cref="PerComponentDiagnosticDigests"/> on a registry sealed over the same
        /// adapter set.
        /// </param>
        /// <param name="divergence">
        /// The first disagreement in schedule order, or <c>default</c> when there is none.
        /// </param>
        /// <returns><c>true</c> when the two sides disagree.</returns>
        /// <remarks>
        /// A count mismatch is reported as a divergence at the first index past the shorter
        /// side rather than thrown, because the comparison happens over a trace read from
        /// disk: a truncated file must produce a diagnosable report, not an exception in the
        /// reporting path. A caller that wants the count asserted checks
        /// <see cref="Count"/> itself.
        /// </remarks>
        public bool TryFindFirstDivergingComponent(
            IReadOnlyList<ulong> observed, out ComponentDivergence divergence) =>
            TryFindFirstDivergingComponent(PerComponentDiagnosticDigests(), observed, out divergence);

        /// <summary>
        /// Names the first component on which two recorded digest lists disagree, without
        /// consulting live state.
        /// </summary>
        /// <remarks>
        /// This is the form the harness uses: both sides of a cross-process comparison are
        /// files, and neither is the state this process is holding. Passing both lists in also
        /// lets a caller compare the exact digests
        /// (<see cref="PerComponentExactDigests"/>) rather than the diagnostic ones — the same
        /// component identity, a different question.
        /// </remarks>
        public bool TryFindFirstDivergingComponent(
            IReadOnlyList<ulong> expectedDigests,
            IReadOnlyList<ulong> observed,
            out ComponentDivergence divergence)
        {
            EnsureSealed();
            if (expectedDigests == null) throw new ArgumentNullException(nameof(expectedDigests));
            if (observed == null) throw new ArgumentNullException(nameof(observed));
            if (expectedDigests.Count != _adapters.Count)
                throw new ArgumentException(
                    "Expected " + _adapters.Count + " digests for this registry, got " +
                    expectedDigests.Count + ". The reference side must come from this registry; " +
                    "only the observed side may be short.", nameof(expectedDigests));

            IReadOnlyList<ulong> expected = expectedDigests;
            int shared = expected.Count < observed.Count ? expected.Count : observed.Count;

            for (int i = 0; i < shared; i++)
            {
                if (expected[i] == observed[i]) continue;
                divergence = new ComponentDivergence(
                    i, _adapters[i].ComponentType, _adapters[i].SchemaVersion,
                    expected[i], observed[i]);
                return true;
            }

            if (expected.Count != observed.Count)
            {
                // The lists ran out at different points. Report at the first index past the
                // shorter one and name the component there if this registry still has it —
                // the identity is what makes the report actionable, and a missing identity is
                // better than a wrong one.
                bool haveIdentity = shared < _adapters.Count;
                divergence = new ComponentDivergence(
                    shared,
                    haveIdentity ? _adapters[shared].ComponentType : default,
                    haveIdentity ? _adapters[shared].SchemaVersion : (ushort)0,
                    shared < expected.Count ? expected[shared] : 0UL,
                    shared < observed.Count ? observed[shared] : 0UL);
                return true;
            }

            divergence = default;
            return false;
        }

        void EnsureSealed()
        {
            if (!_sealed)
                throw new InvalidOperationException("Seal the state adapter registry before use.");
        }
    }
}
