using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Thrown when a session that HAS authority is asked to carry an owner-prediction
    /// path. A distinct type, for the same reason
    /// <see cref="MapColliderRevisionDriftException"/> is one: this is not "a system
    /// failed to register" — it is a §C11 role violation, and the operator response is
    /// different (compose <c>PredictingOwner</c>, or do not register the path at all).
    /// Named so a test can assert the refusal BY NAME rather than by string matching a
    /// generic <see cref="InvalidOperationException"/>.
    /// </summary>
    public sealed class HostNeverPredictsException : InvalidOperationException
    {
        public HostNeverPredictsException(string message) : base(message) { }
    }

    /// <summary>
    /// D-3b M1 — the §C11 host-never-predicts guard, and the bundle's FIRST landed test.
    ///
    /// <para><b>What it mechanically asserts:</b> <i>an authoritative session never
    /// constructs, registers, or ticks a prediction path.</i> Made checkable by one
    /// marker (<see cref="IOwnerPredictionPath"/>) and one seam
    /// (<c>SimulationHostBootstrap.RegisterSessionSystem</c>), so the check is a fact of
    /// the code rather than a convention nobody enforces.</para>
    ///
    /// <para><b>It keys on authority, never on an NGO role.</b> §C11's Predicts column is
    /// ✅ for exactly one role — the owning client — and that role is the only one this
    /// process models as
    /// <see cref="SimulationAuthority.PredictingOwner"/>. Offline, listen host and
    /// dedicated server all compose as <see cref="SimulationAuthority.Server"/>, and
    /// §C11 marks all three ❌; a remote client is
    /// <see cref="SimulationAuthority.Observer"/> and is ❌ as well. So the rule is
    /// total over the enum and needs no <c>Unity.Netcode</c> reference to state.</para>
    ///
    /// <para><b>Fail closed, and refuse rather than skip.</b> §C9's discipline and the
    /// <c>C1Unavailable*</c> precedent: a silently skipped registration is
    /// indistinguishable from one that never happened, which is precisely the false
    /// green this guard exists to prevent. An unrecognised or default authority value
    /// (a session that has not bound yet) is therefore treated as authoritative — the
    /// safe direction, since the only permissive value is an explicit
    /// <see cref="SimulationAuthority.PredictingOwner"/>.</para>
    ///
    /// <para><b>Zero protocol atoms.</b> A static class and an exception type in
    /// <c>Runtime</c> are not A2-006 surface (the surface is rooted at
    /// <c>Assets/Scripts/Simulation/</c>); the M0 fingerprint is re-measured
    /// byte-identically after this milestone rather than assumed.</para>
    /// </summary>
    public static class OwnerPredictionPathGuard
    {
        /// <summary>
        /// The §C11 anchor, quoted in every refusal so the message names the contract
        /// it enforces and a test can assert the refusal by name AND by clause.
        /// </summary>
        public const string ContractAnchor = "§C11";

        /// <summary>
        /// The one permissive answer. §C11's Predicts column is ✅ for the owning client
        /// and ❌ for every other role; <see cref="SimulationAuthority.PredictingOwner"/>
        /// is how this process spells "owning client".
        /// </summary>
        public static bool MayCarryPredictionPath(SimulationAuthority authority) =>
            authority == SimulationAuthority.PredictingOwner;

        /// <summary>True when <paramref name="candidate"/> is an owner-prediction path.</summary>
        public static bool IsPredictionPath(object candidate) =>
            candidate is IOwnerPredictionPath;

        /// <summary>
        /// The registration seam's guard. Called for EVERY system a session registers —
        /// the ones the composition installs itself and the ones a later milestone adds
        /// through the public seam — so a prediction path cannot enter an authoritative
        /// session by any route.
        /// </summary>
        /// <exception cref="HostNeverPredictsException">
        /// <paramref name="candidate"/> is an <see cref="IOwnerPredictionPath"/> and
        /// <paramref name="authority"/> is not
        /// <see cref="SimulationAuthority.PredictingOwner"/>.
        /// </exception>
        public static void VerifyRegistrationOrThrow(
            SimulationAuthority authority, object candidate)
        {
            if (!IsPredictionPath(candidate)) return;
            if (MayCarryPredictionPath(authority)) return;

            throw new HostNeverPredictsException(
                "host-never-predicts: " + ContractAnchor + " forbids a session with " +
                "authority '" + DescribeAuthority(authority) + "' from registering the " +
                "IOwnerPredictionPath '" + DescribeCandidate(candidate) + "'. A host has " +
                "authority, so it must not also predict — predicting on top of authority " +
                "double-simulates and bypasses the correction path. Offline, listen host " +
                "and dedicated server all compose as SimulationAuthority.Server and are " +
                "all ❌ in the " + ContractAnchor + " table; only " +
                "SimulationAuthority.PredictingOwner (the owning client) may carry a " +
                "prediction path. Compose the client session as PredictingOwner, or do " +
                "not register this path.");
        }

        /// <summary>
        /// The composition-level twin, for a caller that has already counted what it
        /// registered. Same rule, stated over a count rather than an instance, so a
        /// bound session can be re-verified without re-enumerating a sealed pipeline
        /// (<c>SimPipeline</c> deliberately exposes ids, not instances).
        /// </summary>
        /// <exception cref="HostNeverPredictsException">
        /// <paramref name="predictionPathCount"/> is nonzero and
        /// <paramref name="authority"/> is not
        /// <see cref="SimulationAuthority.PredictingOwner"/>.
        /// </exception>
        public static void VerifyCompositionOrThrow(
            SimulationAuthority authority, int predictionPathCount)
        {
            if (predictionPathCount < 0)
                throw new ArgumentOutOfRangeException(nameof(predictionPathCount));
            if (predictionPathCount == 0) return;
            if (MayCarryPredictionPath(authority)) return;

            throw new HostNeverPredictsException(
                "host-never-predicts: " + ContractAnchor + " forbids a session with " +
                "authority '" + DescribeAuthority(authority) + "' from carrying " +
                predictionPathCount + " IOwnerPredictionPath system(s). An authoritative " +
                "session that also predicts double-simulates and bypasses the correction " +
                "path.");
        }

        static string DescribeAuthority(SimulationAuthority authority) =>
            Enum.IsDefined(typeof(SimulationAuthority), authority)
                ? authority.ToString()
                : "unbound/undefined(" + (int)authority + ")";

        static string DescribeCandidate(object candidate) =>
            candidate == null ? "<null>" : candidate.GetType().FullName;
    }
}
