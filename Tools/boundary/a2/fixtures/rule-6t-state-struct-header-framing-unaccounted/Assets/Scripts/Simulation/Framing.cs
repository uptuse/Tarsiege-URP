// Scaffolding for rule-6t, not a second planted violation: the framing column names a
// real const, so the fixture has to declare one for the contract to be expressible at
// all. It sits in its own file rather than in Contracts.cs so the valid tree — and every
// other fixture's baseline fingerprint — is untouched.
//
// Nothing here is wrong. The planted defect is entirely in config.tsv: DemoHealthState
// is declared as 'header'-framed while its codec size still carries only the field sum.

namespace Tarsiege.Simulation
{
    public static class SimStateBytes
    {
        public const int HeaderSize = 2;
    }
}
