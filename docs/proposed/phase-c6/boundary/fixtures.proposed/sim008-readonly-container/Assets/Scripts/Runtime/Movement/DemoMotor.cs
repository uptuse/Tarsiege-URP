// PLANTED: `readonly List<int> _pendingImpulses` with no [SimField].
//
// `readonly` pins the BINDING, not the object. This field can never point at a different
// list, and its contents change every tick — so it carries exactly as much simulation state
// as a non-readonly one. A gate that skipped it because of a keyword describing the binding
// would be reporting on syntax rather than on state; A2-002 was rewritten for this reason and
// SIM008 reads the same reviewed table, Tools/boundary/a2/mutable-containers.tsv, so the two
// gates cannot end up with two different answers about the same field.

using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class DemoMotor
    {
        [SimField(SimFieldClass.SimState)]
        float _speed;

        [SimField(SimFieldClass.SimState)]
        bool _grounded;

        readonly List<int> _pendingImpulses = new List<int>();       // <-- planted

        [SimField(SimFieldClass.TickScratch)]
        readonly List<int> _contactsThisTick = new List<int>();

        public void Tick(float dt)
        {
            for (int i = 0; i < _pendingImpulses.Count; i++) _speed += _pendingImpulses[i] * dt;
            _pendingImpulses.Clear();
            _grounded = _speed <= 0f;
            _contactsThisTick.Clear();
        }

        public float CaptureSpeed() => _speed;
        public void RestoreSpeed(float speed) => _speed = speed;
    }
}
