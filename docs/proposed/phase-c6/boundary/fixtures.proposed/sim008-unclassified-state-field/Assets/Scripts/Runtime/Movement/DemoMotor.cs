// PLANTED: `_drag` is a mutable instance field on a component the registry owns, with no
// [SimField]. §C6: "an unclassified mutable field in a simulation component fails the build."
//
// This is the case a round-trip test can never catch. The adapter's codec and its hash are
// built from the same field list, so a field neither knows about is omitted from both sides
// and cancels out — capture → mutate → restore still returns the same hash. Contract 1's T4
// catches it at test time; SIM008 is that test promoted to a build failure.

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

        float _drag;                                   // <-- planted

        [SimField(SimFieldClass.TickScratch)]
        readonly List<int> _contactsThisTick = new List<int>();

        public void Tick(float dt)
        {
            _drag = 0.02f;
            _speed -= _speed * _drag * dt;
            _grounded = _speed <= 0f;
            _contactsThisTick.Clear();
        }

        public float CaptureSpeed() => _speed;
        public void RestoreSpeed(float speed) => _speed = speed;
    }
}
