using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class HealthStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(4);

        readonly Health _health;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => HealthState.CurrentSchemaVersion;

        public HealthStateAdapter(Health health) =>
            _health = health != null ? health : throw new ArgumentNullException(nameof(health));

        public byte[] Capture() =>
            HealthStateCodec.Serialize(_health.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _health.RestoreSimulationState(HealthStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            HealthState state = _health.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            HealthState state = _health.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _health.CaptureSimulationState().Validate();
    }
}
