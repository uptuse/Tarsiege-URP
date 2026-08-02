// The registration call site. Explicit, concrete, one per adapter.
//
// SIM009 reads the static type of each Register argument. `new DemoMotorAdapter(motor)` binds
// to a concrete type, so the registry's contents are statically knowable and completeness can
// be checked. Anything that hides the type behind the interface — a loop over a collection, a
// factory return, Activator.CreateInstance — is reported instead of followed. §C6 names that
// failure mode directly: "SIM009 is written against the registration call site and a registry
// built by reflection defeats it — require explicit registration."

using Tarsiege.Simulation;

namespace Tarsiege
{
    public static class DemoAdapterSet
    {
        public const int ExpectedAdapterCount = 1;

        public static ComposedStateAdapterRegistry Build(DemoMotor motor)
        {
            var registry = new ComposedStateAdapterRegistry();
            registry.Register(new DemoMotorAdapter(motor));
            registry.Seal();
            return registry;
        }
    }
}
