using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Process-wide simulation health signals. A capped catch-up loop may defer work,
    /// but it must never silently delete accumulated time.
    /// </summary>
    public static class SimulationDiagnostics
    {
        public static event Action<int> TickOverrun;

        public static long TickOverrunObservations { get; private set; }
        
        public static int LastReporterInstanceId { get; private set; }
        public static string LastReporterName { get; private set; } = "";
        public static int MaximumBacklogTicks { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            TickOverrun = null;
            ResetSessionObservations();
        }
        public static void ResetSessionObservations()
        {
            TickOverrunObservations = 0;
            LastReporterInstanceId = 0;
            LastReporterName = "";
            MaximumBacklogTicks = 0;
        }
        /// <summary>
        /// Latches optional telemetry/replay work off for the current session.
        /// Only ResetSessionObservations may re-enable it.
        /// </summary>



public static void ReportTickOverrun(int backlogTicks,
                                             int reporterInstanceId = 0,
                                             string reporterName = "")
        {
            int bounded = Mathf.Max(1, backlogTicks);
            LastReporterInstanceId = reporterInstanceId;
            LastReporterName = reporterName ?? "";
            TickOverrunObservations++;
            MaximumBacklogTicks = Mathf.Max(MaximumBacklogTicks, bounded);
            TickOverrun?.Invoke(bounded);
        }
    }
}
