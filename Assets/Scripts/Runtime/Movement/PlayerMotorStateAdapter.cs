using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class PlayerMotorStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(1);

        readonly PlayerMotor _motor;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => PlayerMovementState.CurrentSchemaVersion;

        public PlayerMotorStateAdapter(PlayerMotor motor) =>
            _motor = motor != null ? motor : throw new ArgumentNullException(nameof(motor));

        public byte[] Capture() =>
            PlayerMovementStateCodec.Serialize(_motor.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _motor.RestoreSimulationState(PlayerMovementStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            PlayerMovementState state = _motor.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            PlayerMovementState state = _motor.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _motor.CaptureSimulationState().Validate();
    }
}
