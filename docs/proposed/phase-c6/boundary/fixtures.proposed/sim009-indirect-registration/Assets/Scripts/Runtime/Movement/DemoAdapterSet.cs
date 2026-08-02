// PLANTED: §C6 failure mode (a) — "a registry built by reflection defeats it".
//
// Every adapter is still registered. The registry is still complete at runtime. What is gone
// is the ability of any static analysis to say so: the Register argument's static type is
// IComponentStateAdapter, and the concrete type behind it is decided by a loop over a list
// that some other file might append to.
//
// This is the shape a helpful refactor produces — "collect the adapters, then register them"
// reads better than three explicit calls — and it silently converts SIM009 from a proof into
// a formality. The rule reports the call site rather than trying to follow the value, because
// following it means dataflow, dataflow across a factory means guessing, and a guess here
// produces a registry the analyzer believes is complete when it is not.
//
// The fix is not to weaken the rule. It is to call Register with the concrete adapter at the
// site, which costs one line per adapter and is the only version a machine can check.

using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege
{
    public static class DemoAdapterSet
    {
        public const int ExpectedAdapterCount = 1;

        public static ComposedStateAdapterRegistry Build(DemoMotor motor)
        {
            var registry = new ComposedStateAdapterRegistry();

            var adapters = new List<IComponentStateAdapter> { new DemoMotorAdapter(motor) };
            foreach (IComponentStateAdapter adapter in adapters)
                registry.Register(adapter);                            // <-- planted

            registry.Seal();
            return registry;
        }
    }
}
