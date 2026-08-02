using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class PackControllerStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType =
            new ComponentTypeId(7);

        readonly PackController _packs;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => PackControllerState.CurrentSchemaVersion;

        public PackControllerStateAdapter(PackController packs) =>
            _packs = packs != null ? packs :
                throw new ArgumentNullException(nameof(packs));

        public byte[] Capture() =>
            PackControllerStateCodec.Serialize(
                _packs.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _packs.RestoreSimulationState(
                PackControllerStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            PackControllerState state = _packs.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            PackControllerState state = _packs.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _packs.CaptureSimulationState().Validate();
    }
}
