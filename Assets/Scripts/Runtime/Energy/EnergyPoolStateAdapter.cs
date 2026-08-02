using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class EnergyPoolStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(3);

        readonly EnergyPool _pool;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => EnergyPoolState.CurrentSchemaVersion;

        public EnergyPoolStateAdapter(EnergyPool pool) =>
            _pool = pool != null ? pool : throw new ArgumentNullException(nameof(pool));

        public byte[] Capture() =>
            EnergyPoolStateCodec.Serialize(_pool.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _pool.RestoreSimulationState(EnergyPoolStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            EnergyPoolState state = _pool.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            EnergyPoolState state = _pool.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _pool.CaptureSimulationState().Validate();
    }
}
