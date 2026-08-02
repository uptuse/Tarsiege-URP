using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class WeaponControllerStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(5);
        readonly WeaponController _weapons;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => WeaponControllerState.CurrentSchemaVersion;

        public WeaponControllerStateAdapter(WeaponController weapons) =>
            _weapons = weapons != null ? weapons :
                throw new ArgumentNullException(nameof(weapons));

        public byte[] Capture() =>
            WeaponControllerStateCodec.Serialize(_weapons.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _weapons.RestoreSimulationState(
                WeaponControllerStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            WeaponControllerState state = _weapons.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            WeaponControllerState state = _weapons.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _weapons.CaptureSimulationState().Validate();
    }
}
