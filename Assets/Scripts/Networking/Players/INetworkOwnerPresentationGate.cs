namespace Tarsiege.Networking
{
    /// <summary>
    /// Networking-owned boundary for enabling presentation that belongs exclusively
    /// to the local player. Implementations live in client-only presentation code.
    /// </summary>
    public interface INetworkOwnerPresentationGate
    {
        void SetOwnerPresentation(bool enabled);
    }
}
