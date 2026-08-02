using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Version numbers that cross the process boundary. They are deliberately centralized so a
    /// protocol or trace-schema change is an explicit compatibility decision and a reviewable diff.
    /// </summary>
    public static class TarsiegeProtocol
    {
        /// <summary>NGO connection compatibility version.</summary>
        public const ushort Version = SimulationProtocol.Version;

        /// <summary>Version of the machine-readable NDJSON evidence schema.</summary>
        public const int TraceSchemaVersion = 1;
    }
}
