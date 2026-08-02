using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class GroundProbeStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType =
            new ComponentTypeId(2);

        readonly GroundProbe _probe;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => GroundProbeState.CurrentSchemaVersion;

        public GroundProbeStateAdapter(GroundProbe probe) =>
            _probe = probe != null ? probe :
                throw new ArgumentNullException(nameof(probe));

        public byte[] Capture() =>
            GroundProbeStateCodec.Serialize(default);

        public void Restore(ReadOnlySpan<byte> state) =>
            GroundProbeStateCodec.Deserialize(state);

        public void AppendExactState(ref StateHashBuilder builder) { }
        public void AppendDiagnosticState(ref StateHashBuilder builder) { }

        public StateValidationResult Validate() =>
            _probe != null
                ? StateValidationResult.Valid
                : StateValidationResult.Invalid("ground_probe.missing");
    }
}
