// PLANTED: [SimStateOwner] removed from a registered adapter.
//
// Without the link, the state surface collapses to the adapter's own fields — one readonly
// reference to a component — and DemoMotor's classified state is outside every sweep. Two
// SIM009 findings follow, which is correct: the adapter does not say what it owns, and
// DemoMotor declares SimState that no registered adapter claims. Both name the same missing
// line, from the two directions a reader might arrive from.

using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class DemoMotorAdapter : IComponentStateAdapter      // <-- [SimStateOwner] planted away
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(1);

        readonly DemoMotor _motor;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => 1;

        public DemoMotorAdapter(DemoMotor motor) =>
            _motor = motor ?? throw new ArgumentNullException(nameof(motor));

        public byte[] Capture() => BitConverter.GetBytes(_motor.CaptureSpeed());

        public void Restore(ReadOnlySpan<byte> state) =>
            _motor.RestoreSpeed(BitConverter.ToSingle(state));

        public void AppendExactState(ref StateHashBuilder builder) =>
            builder.AppendSingle(_motor.CaptureSpeed());

        public void AppendDiagnosticState(ref StateHashBuilder builder) =>
            builder.AppendSingle(_motor.CaptureSpeed());

        public StateValidationResult Validate() => StateValidationResult.Valid;
    }
}
