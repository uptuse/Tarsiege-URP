// The component. Every mutable instance field carries a §C6 classification, including the
// ones that are deliberately NOT captured — Presentation and TickScratch are classifications,
// and declaring one is how a field says it is not state.
//
// Not a MonoBehaviour: the fixture tree references no Unity assembly, so the suite runs
// anywhere. SIM008 reads fields off the symbol either way.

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

        // A multi-declarator field. The rg gate's scanner cannot split these and counts the
        // whole declaration as one unclassified field (its MULTI case); Roslyn gives each
        // declarator its own symbol, so both are classified here and both are checked.
        [SimField(SimFieldClass.SimState)]
        float _pitch, _yaw;

        [SimField(SimFieldClass.SimConfig)]
        readonly float _maxSpeed = 100f;

        [SimField(SimFieldClass.DerivedCache)]
        float _speedSquared;

        [SimField(SimFieldClass.TickScratch)]
        readonly List<int> _contactsThisTick = new List<int>();

        [SimField(SimFieldClass.Presentation)]
        float _leanAngle;

        // Const and static are outside the sweep: neither is per-instance simulation state.
        const float Gravity = -9.81f;
        static int _instances;

        // An auto-property's backing field is implicitly declared and cannot be annotated.
        // Reporting it would be a finding with no valid fix, so SIM008 skips it.
        public float Speed => _speed;
        public bool Grounded { get; private set; }

        public void Tick(float dt)
        {
            _speed += Gravity * dt;
            _speedSquared = _speed * _speed;
            _grounded = _speed <= 0f;
            Grounded = _grounded;
            _instances = 1;
            _contactsThisTick.Clear();
            _leanAngle = _pitch + _yaw + _maxSpeed;
        }

        public float CaptureSpeed() => _speed;
        public void RestoreSpeed(float speed) => _speed = speed;
    }
}
