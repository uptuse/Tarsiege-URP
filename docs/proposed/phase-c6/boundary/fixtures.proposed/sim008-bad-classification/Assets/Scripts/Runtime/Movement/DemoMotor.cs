// PLANTED: `[SimField((SimFieldClass)99)]` — a classification that compiles and means nothing.
//
// C# lets any integer be cast to an enum, so this is a legal attribute argument and reads, to
// every human and every text search, exactly like a classification. It is the failure mode a
// presence check cannot see: the field HAS a [SimField], so "is it annotated" says yes, and
// the value it carries names no class in the table §C6 defines. A2-002 makes the same check
// on the rg side; both gates validate the argument, not just its presence.

using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class DemoMotor
    {
        [SimField(SimFieldClass.SimState)]
        float _speed;

        [SimField((SimFieldClass)99)]
        bool _grounded;                                 // <-- planted

        [SimField(SimFieldClass.TickScratch)]
        readonly List<int> _contactsThisTick = new List<int>();

        public void Tick(float dt)
        {
            _speed -= dt;
            _grounded = _speed <= 0f;
            _contactsThisTick.Clear();
        }

        public float CaptureSpeed() => _speed;
        public void RestoreSpeed(float speed) => _speed = speed;
    }
}
