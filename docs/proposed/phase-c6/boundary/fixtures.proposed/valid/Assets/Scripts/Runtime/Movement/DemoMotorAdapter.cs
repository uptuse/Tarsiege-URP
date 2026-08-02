// The adapter. [SimStateOwner] is the declared link SIM009 follows from the registration call
// site back to the component whose fields carry the state — see
// docs/proposed/phase-c6/SimStateOwnerAttribute.cs.proposed for why it is declared rather
// than inferred from the constructor parameter.

using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    [SimStateOwner(typeof(DemoMotor))]
    public sealed class DemoMotorAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(1);

        // readonly, and not a mutable container: the binding is pinned and the referent is a
        // component, not a collection. SIM008 skips it. This is the field that makes the
        // adapter a wrapper and the component the state — which is exactly why sweeping the
        // adapter alone would prove nothing.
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
