using System;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Monotonic evidence-only scenario clock. NetworkManager.ServerTime is an estimate and may
    /// move backward while synchronizing or under packet loss; scenario progress must not.
    /// </summary>
    public sealed class B1ScenarioTimeline
    {
        public const byte WarmupPhase = 0;
        public const byte CoursePhase = 1;
        public const byte CombatPhase = 2;
        public const byte CompletePhase = 3;

        public const double WarmupSeconds = 5d;
        public const double CourseEndSeconds = 30d;
        public const double CombatEndSeconds = 50d;

        double _startServerTime = double.NaN;
        double _elapsed = -1d;

        public double StartServerTime => _startServerTime;
        public double Elapsed => _elapsed;
        public byte Phase => PhaseForElapsed(_elapsed);

        /// <summary>
        /// Advances from an observed network-time sample. Returns false until the shared start time
        /// has been reached. Once started, elapsed time and phase can only move forward.
        /// </summary>
        public bool TryAdvance(double startServerTime, double observedServerTime, out double elapsed)
        {
            elapsed = _elapsed;
            if (!Finite(startServerTime) || !Finite(observedServerTime) || startServerTime < 0d)
                return false;

            if (double.IsNaN(_startServerTime) || startServerTime != _startServerTime)
            {
                _startServerTime = startServerTime;
                _elapsed = -1d;
            }

            double candidate = observedServerTime - _startServerTime;
            if (candidate < 0d && _elapsed < 0d)
                return false;

            if (candidate > _elapsed)
                _elapsed = candidate;
            if (_elapsed < 0d)
                _elapsed = 0d;

            elapsed = _elapsed;
            return true;
        }

        public static byte PhaseForElapsed(double elapsed)
        {
            if (elapsed < WarmupSeconds) return WarmupPhase;
            if (elapsed < CourseEndSeconds) return CoursePhase;
            if (elapsed < CombatEndSeconds) return CombatPhase;
            return CompletePhase;
        }

        public static bool IsMonotonicPhase(byte committedPhase, byte candidatePhase)
        {
            return candidatePhase <= CompletePhase && candidatePhase >= committedPhase;
        }

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
