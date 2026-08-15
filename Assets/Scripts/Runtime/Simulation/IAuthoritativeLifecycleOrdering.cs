using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// D-8's production boundary over one authoritative entity generation.
    /// Implementations fail closed: callers must publish the final state, finish
    /// committed effects, and only then authorize removal.
    /// </summary>
    public interface IAuthoritativeLifecycleOrdering
    {
        bool TryBegin(EntityId entity, out SimDiagnosticCode code);
        bool TryEmitFinalState(EntityId entity, out SimDiagnosticCode code);
        bool TryEmitCommittedEffects(EntityId entity, out SimDiagnosticCode code);
        bool TryEmitDespawn(EntityId entity, out SimDiagnosticCode code);
        bool TryGetCurrent(EntityId entity, out uint generation, out byte ordinal);
    }
}
