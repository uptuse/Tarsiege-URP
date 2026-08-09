using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3b M2 — the client-side session composition, the half that is a PURE decision
    /// and therefore belongs in EditMode.
    ///
    /// <para><b>Why the bound-session assertions are not here.</b>
    /// <c>AddComponent&lt;SimulationHostBootstrap&gt;()</c> in edit mode leaves
    /// <c>Instance</c> and <c>Host</c> null — Unity does not run <c>Awake</c> for a
    /// non-<c>ExecuteAlways</c> MonoBehaviour outside play mode — so anything asserted
    /// over a BOUND composition is PlayMode by construction. That was measured at M1 and
    /// recorded in <c>D3bHostNeverPredictsTests</c>; M2 inherits the same split, and its
    /// bound half is <c>D3bClientSessionPlayModeTests</c>. This is a DEVIATION from the
    /// plan's §3.2 test list, which named four <c>D3bClientSessionCompositionTests</c>
    /// members without knowing the constraint: three of them need a bound session and
    /// have moved, under the same precedent, keeping their pre-declared names.</para>
    ///
    /// <para>What stays here is the §C11 role→authority mapping —
    /// <see cref="SandboxSimulationSessionInstaller.AuthorityForRole"/> — which is the
    /// decision M2 actually makes. Stating it as a pure function is what lets it be
    /// asserted TOTALLY over <see cref="LaunchRole"/> rather than spot-checked on the
    /// two roles we happen to remember.</para>
    ///
    /// <para>Zero protocol atoms: nothing in this milestone lives under
    /// <c>Assets/Scripts/Simulation/</c>.</para>
    /// </summary>
    public sealed class D3bClientSessionCompositionTests
    {
        [Test]
        public void AClientRoleComposesAPredictingOwnerSession()
        {
            Assert.That(
                SandboxSimulationSessionInstaller.AuthorityForRole(LaunchRole.Client),
                Is.EqualTo(SimulationAuthority.PredictingOwner),
                "D-3b M2 replaces the `client_role` refusal with a real client session; " +
                "a pure client composes PredictingOwner, which is the opposite of " +
                "faking a second server");

            // Total over the enum, not a spot check: every role that OWNS the simulation
            // — the offline sandbox, a listen host, a dedicated server — composes Server,
            // and §C11 marks all three ❌ for prediction.
            var owning = new List<LaunchRole>();
            foreach (LaunchRole role in (LaunchRole[])Enum.GetValues(typeof(LaunchRole)))
            {
                if (role == LaunchRole.Client) continue;
                owning.Add(role);
                Assert.That(
                    SandboxSimulationSessionInstaller.AuthorityForRole(role),
                    Is.EqualTo(SimulationAuthority.Server),
                    "role " + role + " owns the simulation and must compose Server; the " +
                    "mapping fails CLOSED so a role added later cannot acquire " +
                    "prediction by being forgotten");
            }

            // Non-vacuity: if LaunchRole ever collapsed to the one client value the loop
            // above would assert nothing at all.
            Assert.That(owning, Is.Not.Empty,
                "the enumeration found no owning role — the assertion above would then " +
                "be about nothing");
        }

        [Test]
        public void OnlyTheOwningClientRoleMayCarryAPredictionPath()
        {
            // §C11's Predicts table, restated end to end: from the process ROLE, through
            // the authority M2 composes for it, to the guard M1 landed. Each half is
            // tested elsewhere; this is the composition of the two, which is where a
            // mapping bug would actually live.
            foreach (LaunchRole role in (LaunchRole[])Enum.GetValues(typeof(LaunchRole)))
            {
                SimulationAuthority authority =
                    SandboxSimulationSessionInstaller.AuthorityForRole(role);

                Assert.That(
                    OwnerPredictionPathGuard.MayCarryPredictionPath(authority),
                    Is.EqualTo(role == LaunchRole.Client),
                    "§C11's Predicts column is ✅ for exactly one role (the owning " +
                    "client) and ❌ for Offline, Listen host and Dedicated server — " +
                    "role " + role + " composed as " + authority);
            }
        }
    }
}
