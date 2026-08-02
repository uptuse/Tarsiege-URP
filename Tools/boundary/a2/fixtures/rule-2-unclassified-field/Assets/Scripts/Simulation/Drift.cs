// PLANTED VIOLATION (A2-002). _pendingCorrections is authoritative simulation state
// with no §C6 classification, so capture/restore cannot know whether to carry it.
namespace Tarsiege.Simulation
{
    public sealed class DriftTracker
    {
        int _pendingCorrections;

        public void Note() => _pendingCorrections++;
        public int Pending => _pendingCorrections;
    }
}
