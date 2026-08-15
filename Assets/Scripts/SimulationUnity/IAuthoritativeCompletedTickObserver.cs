using Tarsiege.Simulation;

namespace Tarsiege.SimulationUnity
{
    /// <summary>
    /// Receives the serial host's committed logical-tick boundary after backlog accounting.
    /// Only a live server host may bind this observer. PlayerMotor diagnostics never reach it.
    /// </summary>
    public interface IAuthoritativeCompletedTickObserver
    {
        void OnAuthoritativeCompletedTick(
            SimTick completedTick,
            int backlogTicks,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            ulong sessionGeneration);
    }
}
