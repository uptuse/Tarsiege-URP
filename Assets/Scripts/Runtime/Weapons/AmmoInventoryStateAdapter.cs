using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class AmmoInventoryStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(6);

        readonly AmmoInventory _ammo;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => AmmoInventoryState.CurrentSchemaVersion;

        public AmmoInventoryStateAdapter(AmmoInventory ammo) =>
            _ammo = ammo != null ? ammo : throw new ArgumentNullException(nameof(ammo));

        public byte[] Capture() =>
            AmmoInventoryStateCodec.Serialize(_ammo.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _ammo.RestoreSimulationState(AmmoInventoryStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            AmmoInventoryState state = _ammo.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            AmmoInventoryState state = _ammo.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _ammo.CaptureSimulationState().Validate();
    }
}
