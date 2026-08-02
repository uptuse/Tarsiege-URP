// PLANTED: the durability failure this whole rule exists for.
//
// docs/MULTIPLAYER_C_EXECUTION_MAP.md §6, verbatim: "Someone adds ShieldPack with SimState
// fields, forgets to register an adapter. Every test passes; restore silently drops it."
//
// Everything here is correct in isolation. The fields are classified, the class is in the
// simulation role, it compiles, and it would work perfectly in a single-process game. What is
// missing is a line in a file it does not own: nothing registers an adapter for it, so
// CaptureAll returns without it and RestoreAll restores around it. No test in the tree fails.
//
// This is why SIM009 is called the single most important durability item in Phase C: it is
// the only mechanism that makes the completeness argument still true a month after it lands.

using Tarsiege.Simulation;

namespace Tarsiege
{
    public sealed class DemoShieldPack
    {
        [SimField(SimFieldClass.SimState)]
        float _charge;

        [SimField(SimFieldClass.SimState)]
        bool _active;

        [SimField(SimFieldClass.SimConfig)]
        readonly float _rechargeRate = 12f;

        public void Tick(float dt)
        {
            if (!_active) _charge += _rechargeRate * dt;
        }
    }
}
