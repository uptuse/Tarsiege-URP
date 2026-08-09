namespace Tarsiege.Networking
{
    /// <summary>
    /// D-3b row 4b, ruling OQ-B3 — <b>THE TWO-WRITERS RULE</b>, and nothing else.
    ///
    /// <para><b>Why it is a plain static class and not a member of
    /// <c>NetworkPlayerOwnership</c>.</b> The rule is a total function of four booleans, and the
    /// only way to prove it is to evaluate it over its whole truth table. Naming
    /// <c>NetworkPlayerOwnership</c> to do that drags <c>Unity.Netcode.Runtime</c> into the
    /// caller's reference set, because the type derives from <c>NetworkBehaviour</c> — and both
    /// test assemblies declare <c>overrideReferences: true</c> with explicit lists, so that
    /// reference is not transitive through <c>Tarsiege.Networking</c> (CS0012). The rule was
    /// moved to where the references already exist rather than the references moved to the rule,
    /// which is what <c>Assets/Tests/CLAUDE.md</c> asks for: asmdef reference additions are a
    /// serial-only surface, and this change needs none.</para>
    ///
    /// <para><c>SandboxSimulationSessionInstaller.AuthorityForRole</c> is the precedent — a
    /// mapping stated as a pure function so it can be asserted TOTALLY instead of inferred from a
    /// branch inside a lifecycle callback. That one works because its host is a
    /// <c>MonoBehaviour</c>; this one makes the host nothing at all, which is the stronger form
    /// of the same idea.</para>
    ///
    /// <para><b>The conflict the rule removes.</b> While the owner predicts,
    /// <c>PlayerMotor</c> writes the avatar's transform every tick. The Phase-1
    /// <c>NetworkTransform</c> is server-authoritative, so on a client it is an INTERPOLATOR: it
    /// also writes that transform, from server snapshots one RTT old. Two writers on one
    /// transform is not a race that resolves — it is the prediction being erased every frame by
    /// the latency it exists to hide.</para>
    ///
    /// <para><b>Keyed on (ownership ∧ prediction enabled), and remotes are UNTOUCHED.</b> A
    /// remote proxy has no predictor and the interpolator is the only thing that can move it;
    /// its replacement is <c>RemoteSnapshotBuffer</c> (§C15.3) and belongs to D-6. So does
    /// DELETING the component. OQ-B3 rules the mechanism RUNTIME on purpose: a prefab or forge
    /// edit would change every instance, including the server's own publisher and every remote
    /// proxy, which is a different change with a different blast radius.</para>
    /// </summary>
    public static class PredictedOwnerTransformPolicy
    {
        /// <summary>
        /// Whether this instance must stop applying replicated transform state because it is
        /// predicting its own movement. True for exactly one of the sixteen input combinations:
        /// the owner, on a pure client, with a prediction path actually bound.
        ///
        /// <para><paramref name="predictionPathBound"/> is the BIND having happened, not the
        /// intent to bind. Fail-closed: a session that composed no prediction path leaves the
        /// interpolator as the only writer, so suppressing there would produce an avatar with no
        /// writer at all — frozen rather than merely laggy.</para>
        /// </summary>
        public static bool Suppresses(
            bool isOwner, bool isClient, bool isServer, bool predictionPathBound) =>
            isOwner && isClient && !isServer && predictionPathBound;
    }
}
