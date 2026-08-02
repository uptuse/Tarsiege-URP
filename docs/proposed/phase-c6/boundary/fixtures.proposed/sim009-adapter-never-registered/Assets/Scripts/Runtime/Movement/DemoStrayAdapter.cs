// PLANTED: a complete, correct adapter that nothing registers.
//
// C3's failure mode (c), verbatim: "An adapter is written but never registered; only C6's
// analyzer catches that." It has a stable ComponentTypeId, a schema version, a codec, both
// hash appends and a validator. It declares what it owns. It is dead — and dead in the one
// way that looks alive, because reviewing this file finds nothing wrong with it. The defect
// is the absence of a line in DemoAdapterSet.cs.

using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    [SimStateOwner(typeof(DemoMotor))]
    public sealed class DemoStrayAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(9);

        readonly DemoMotor _motor;

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => 1;

        public DemoStrayAdapter(DemoMotor motor) =>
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
