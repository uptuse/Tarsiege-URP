namespace Tarsiege
{
    /// <summary>
    /// The marker every owner-prediction path carries, and the whole reason
    /// <see cref="OwnerPredictionPathGuard"/> can check a negative mechanically.
    ///
    /// <para><b>§C11 is a table, not a sentence.</b> Of the five roles only the
    /// <i>owning client</i> predicts — Offline ❌, Listen host ❌, Dedicated server ❌,
    /// Remote client ❌ — with the reason stated in the contract: <i>"A host has
    /// authority, so it must not also predict — predicting on top of authority
    /// double-simulates and bypasses the correction path."</i> Note that OFFLINE is ❌
    /// too, which is why the guard keys on
    /// <see cref="Tarsiege.Simulation.SimulationAuthority"/> and never on an NGO role:
    /// the offline sandbox composes as
    /// <see cref="Tarsiege.Simulation.SimulationAuthority.Server"/>
    /// (<c>SandboxSimulationSessionInstaller.Install</c>), so one authority-keyed guard
    /// covers offline, listen host and dedicated server at once. Keying it off
    /// <c>NetworkManager.IsHost</c> would leave the offline sandbox ungoverned AND pull
    /// a <c>Unity.Netcode</c> dependency into an assembly that must not have one.</para>
    ///
    /// <para><b>Declared in Runtime, deliberately.</b> D-3b pre-declares ZERO protocol
    /// atoms; the A2-006 surface is rooted at <c>Assets/Scripts/Simulation/</c>, so this
    /// interface lives one rung down the asmdef ladder where it is not surface. That is
    /// verified by measurement at every milestone (the ledger's rule 3), never assumed.
    /// </para>
    ///
    /// <para><b>Nothing implements this yet except test fixtures.</b> D-3b M1 lands the
    /// marker and the guard <i>before</i> anything compiles against a controller —
    /// §7.1's argument is mechanical: the window between "the controller compiles" and
    /// "the role gate exists" is exactly the window in which a host build silently
    /// becomes its own client. M3's <c>OwnerPredictionController</c> is the first and,
    /// by <c>D3bHostNeverPredictsTests</c>, the ONLY production implementor. A second
    /// one is a stop, not a feature.</para>
    ///
    /// <para>Empty on purpose. It carries no members because it declares a <i>role</i>,
    /// not a capability: the guard asks "is this thing a prediction path" at the one
    /// registration seam, and any member here would invite callers to reach through the
    /// marker instead of through the §C3 pipeline.</para>
    /// </summary>
    public interface IOwnerPredictionPath
    {
    }
}
