using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3b M1 — the §C11 host-never-predicts guard, the activation bundle's FIRST
    /// landed test. It lands BEFORE anything compiles against a controller, because
    /// §7.1's argument is mechanical: <i>the window between "the controller compiles"
    /// and "the role gate exists" is exactly the window in which a host build silently
    /// becomes its own client.</i> A guard authored after the controller is a guard
    /// authored against a tree that already had the hole.
    ///
    /// <para><b>The planted red, condition C-B1.</b> A guard that asserts a negative
    /// against a tree where the positive does not yet exist passes VACUOUSLY, and a
    /// vacuous guard is the false green this repository's tooling convention exists to
    /// prevent (<i>"every new gate ships a planted failing fixture — prove it red before
    /// trusting green"</i>). So <see cref="PlantedPredictionPath"/> below is a real
    /// <see cref="ISimSystem"/> that really implements
    /// <see cref="IOwnerPredictionPath"/>, and
    /// <see cref="ThePlantedPredictionPathIsRefused"/> asserts the guard REFUSES it by
    /// name. Its bound-composition twin —
    /// <c>D3bHostNeverPredictsPlayModeTests.ThePlantedPredictionPathIsRefused</c> —
    /// registers the same double into a real <c>SimulationAuthority.Server</c> session
    /// through the shipping installer, which is the miscomposition fixture C-B1
    /// requires. Neither test is satisfied by "today's tree happens to be clean".</para>
    ///
    /// <para><b>Why the bound-session assertions are PlayMode, measured rather than
    /// assumed.</b> <c>AddComponent&lt;SimulationHostBootstrap&gt;()</c> in EDIT mode
    /// leaves <c>Instance</c> null and <c>Host</c> null — Unity does not run
    /// <c>Awake</c> for a non-<c>ExecuteAlways</c> MonoBehaviour outside play mode — so
    /// any assertion over a BOUND composition is PlayMode by construction. That is the
    /// existing precedent too (<c>C4MapRevisionBindGuardPlayModeTests</c>,
    /// <c>C4ShippingSceneBindPlayModeTests</c>). What stays here is the guard's
    /// DECISION, which is a pure static and needs no session at all, plus the two
    /// reflective inventories that make a FUTURE entry point fail rather than escape.
    /// </para>
    ///
    /// <para>Zero protocol atoms: nothing in this milestone lives under
    /// <c>Assets/Scripts/Simulation/</c>.</para>
    /// </summary>
    public sealed class D3bHostNeverPredictsTests
    {
        /// <summary>
        /// The planted prediction path — a do-nothing <see cref="ISimSystem"/> whose
        /// only property is that it IS an <see cref="IOwnerPredictionPath"/>. Its
        /// stable id sits far outside every production id so it can be registered into
        /// a real session without colliding with one.
        /// </summary>
        sealed class PlantedPredictionPath : ISimSystem, IOwnerPredictionPath
        {
            public uint StableSystemId => 90211U;
            public SimStage Stage => SimStage.AcceptAndValidateCommands;
            public short OrderWithinStage => -1;
            public int TickCount { get; private set; }
            public void Tick(in SimContext context) { TickCount++; }
        }

        /// <summary>
        /// The negative control: identical in every respect EXCEPT the marker. Without
        /// it, a guard that threw on every registration would pass every assertion
        /// below — which is the other half of vacuity.
        /// </summary>
        sealed class PlainSystem : ISimSystem
        {
            public uint StableSystemId => 90212U;
            public SimStage Stage => SimStage.AcceptAndValidateCommands;
            public short OrderWithinStage => -1;
            public void Tick(in SimContext context) { }
        }

        // ------------------------------------------------------------------ G2

        [Test]
        public void RegisteringAPredictionPathIntoAServerSessionThrowsByName()
        {
            var planted = new PlantedPredictionPath();

            HostNeverPredictsException thrown =
                Assert.Throws<HostNeverPredictsException>(
                    () => OwnerPredictionPathGuard.VerifyRegistrationOrThrow(
                        SimulationAuthority.Server, planted),
                    "a Server-authority session asked to register an " +
                    "IOwnerPredictionPath must REFUSE, not skip — a silently skipped " +
                    "system is indistinguishable from one that never existed");

            Assert.That(thrown.Message, Does.Contain("host-never-predicts"),
                "the refusal must name the rule it enforces");
            Assert.That(thrown.Message, Does.Contain(OwnerPredictionPathGuard.ContractAnchor),
                "the refusal must cite §C11, the contract clause it comes from");
            Assert.That(thrown.Message, Does.Contain("IOwnerPredictionPath"),
                "the refusal must name the marker, so the operator knows what to remove");
            Assert.That(thrown.Message, Does.Contain(typeof(PlantedPredictionPath).FullName),
                "the refusal must name the offending type, not just the category");
            Assert.That(thrown.Message, Does.Contain("Server"),
                "the refusal must name the authority that made it a violation");
        }

        // --------------------------------------------------- the planted red (C-B1)

        [Test]
        public void ThePlantedPredictionPathIsRefused()
        {
            // Every authority that §C11 marks ❌ — Server (offline, listen host and
            // dedicated server all compose as this), Observer (remote client), and the
            // undefined default an unbound session carries, which is fail-closed.
            SimulationAuthority[] refusing =
            {
                SimulationAuthority.Server,
                SimulationAuthority.Observer,
                default(SimulationAuthority)
            };

            foreach (SimulationAuthority authority in refusing)
            {
                Assert.Throws<HostNeverPredictsException>(
                    () => OwnerPredictionPathGuard.VerifyRegistrationOrThrow(
                        authority, new PlantedPredictionPath()),
                    "authority " + authority + " is ❌ in the §C11 Predicts column and " +
                    "must refuse a prediction path");
                Assert.Throws<HostNeverPredictsException>(
                    () => OwnerPredictionPathGuard.VerifyCompositionOrThrow(authority, 1),
                    "the composition-level twin must refuse the same case");
                Assert.That(
                    OwnerPredictionPathGuard.MayCarryPredictionPath(authority), Is.False);
            }

            // The other direction, so the guard is not a blanket refusal: the ONE role
            // §C11 marks ✅ is permitted, and a system without the marker is permitted
            // everywhere. A guard that threw on everything would pass the block above
            // and be worthless.
            Assert.DoesNotThrow(
                () => OwnerPredictionPathGuard.VerifyRegistrationOrThrow(
                    SimulationAuthority.PredictingOwner, new PlantedPredictionPath()),
                "the owning client is the one role §C11 marks ✅");
            Assert.That(
                OwnerPredictionPathGuard.MayCarryPredictionPath(
                    SimulationAuthority.PredictingOwner), Is.True);
            Assert.DoesNotThrow(
                () => OwnerPredictionPathGuard.VerifyRegistrationOrThrow(
                    SimulationAuthority.Server, new PlainSystem()),
                "a system that is not a prediction path is not this guard's business");
            Assert.DoesNotThrow(
                () => OwnerPredictionPathGuard.VerifyCompositionOrThrow(
                    SimulationAuthority.Server, 0),
                "a Server session carrying zero prediction paths is the normal case");

            // And the marker itself is load-bearing: the double is refused BECAUSE it
            // carries IOwnerPredictionPath, not because of its type name or its id.
            Assert.That(
                OwnerPredictionPathGuard.IsPredictionPath(new PlantedPredictionPath()),
                Is.True);
            Assert.That(
                OwnerPredictionPathGuard.IsPredictionPath(new PlainSystem()), Is.False);
        }

        // ------------------------------------------------------------------ G3

        /// <summary>
        /// Every member in Runtime or Networking that accepts a
        /// <see cref="SimulationAuthority"/>. Pinned so a NEW composition entry point
        /// added later FAILS this test rather than escaping the guard — which is the
        /// property §7.1 asks for and the reason this is an inventory rather than a
        /// spot check on the two seams we happen to know about.
        ///
        /// <para><b>MOVED BY D-3b M5, and this paragraph is the §C11 review the pin's own
        /// message demands.</b> One row is ADDED —
        /// <c>Tarsiege.Runtime|Tarsiege.HealthTombstones.BindSessionAuthority</c> — and nothing
        /// else changes. The pin fired exactly as designed: M5 taught the tombstone ring to
        /// select its retention window from the session's authority (ruling OQ-B8, the client's
        /// window is the correction envelope rather than the rollback depth), and any new member
        /// that can be HANDED an authority has to be looked at before it lands.</para>
        ///
        /// <para><b>The review, stated rather than assumed: it is not a composition entry point
        /// and it cannot become one.</b> It composes no session, registers no
        /// <c>ISimSystem</c>, constructs no <c>SimContext</c> and returns nothing — it READS the
        /// authority and selects between two integers. There is no path from it to
        /// <c>RegisterGuarded</c>, so it cannot grant a prediction path to a session §C11 marks
        /// ❌; the guard in front of every registration is untouched and still the only door.
        /// The alternative — taking a <c>bool</c> so the pin would not fire — was rejected: it
        /// would re-express the authority as an opinion at the call site, which is precisely the
        /// second place a window could be decided and disagree with the role that justifies
        /// it.</para>
        /// </summary>
        /// <para><b>MOVED BY E8, deliberately and under review.</b> Two rows were added, both
        /// belonging to the terminal overrun ladder, and both reviewed against §C11 before this
        /// pin moved:</para>
        /// <list type="bullet">
        /// <item><description><c>ServerOverrunRuntime.OnAuthoritativeCompletedTick</c> accepts an
        /// authority only in order to REFUSE every value but one: it throws unless
        /// <c>authority == Server</c> and <c>executionMode == Live</c> ("Only a live server may
        /// drive the terminal overrun policy"). It widens no role — it is a fail-closed
        /// restatement of §C11's SimAuthority column at the shed → refuse → abort boundary.</description></item>
        /// <item><description><c>NetworkSessionController.OnAuthoritativeCompletedTick</c> is the
        /// forwarding site: it records the completed tick, pumps D-7 late-join admissions, and
        /// hands the authority through unchanged to the runtime above. It supplies no literal, so
        /// <see cref="ExpectedAuthorityLiterals"/> is untouched — which is the correct signature
        /// for a pass-through and is worth stating, because a milestone that quietly introduced a
        /// literal here would be widening §C11's surface rather than plumbing it.</description></item>
        /// </list>
        /// <para>Neither predicts, and neither grants authority: §C11's Predicts column stays ✅
        /// for exactly <c>PredictingOwner</c>, which clause (c) of the test asserts over the whole
        /// enum.</para>
        static readonly string[] ExpectedAuthorityMembers =
        {
            "Tarsiege.Networking|Tarsiege.Networking.NetworkSessionController.OnAuthoritativeCompletedTick",
            "Tarsiege.Networking|Tarsiege.Networking.PooledEntityLifecycleBackend.IsAuthorized",
            "Tarsiege.Networking|Tarsiege.Networking.PooledEntityLifecycleBackend.Tarsiege.SimulationUnity.IEntityLifecycleBackend.IsAuthorized",
            "Tarsiege.Networking|Tarsiege.Networking.SandboxSimulationSessionInstaller.Install",
            "Tarsiege.Networking|Tarsiege.Networking.ServerOverrunRuntime.OnAuthoritativeCompletedTick",
            "Tarsiege.Networking|Tarsiege.Networking.SessionCapabilitiesInstaller.Build",
            "Tarsiege.Networking|Tarsiege.Networking.SessionCapabilitiesInstaller.BuildFromNetworkPrefabs",
            "Tarsiege.Runtime|Tarsiege.HealthTombstones.BindSessionAuthority",
            "Tarsiege.Runtime|Tarsiege.OwnerPredictionPathGuard.DescribeAuthority",
            "Tarsiege.Runtime|Tarsiege.OwnerPredictionPathGuard.MayCarryPredictionPath",
            "Tarsiege.Runtime|Tarsiege.OwnerPredictionPathGuard.VerifyCompositionOrThrow",
            "Tarsiege.Runtime|Tarsiege.OwnerPredictionPathGuard.VerifyRegistrationOrThrow",
            "Tarsiege.Runtime|Tarsiege.SimulationHostBootstrap.BindSession",
            "Tarsiege.Runtime|Tarsiege.SimulationHostBootstrap.BindSession",
            "Tarsiege.Runtime|Tarsiege.SimulationHostBootstrap.BindSessionCore",
            "Tarsiege.Runtime|Tarsiege.SimulationSessionCapabilities..ctor"
        };

        /// <summary>
        /// Every place in shipping code that names an authority VALUE, with comments
        /// stripped. This is the half reflection cannot see: which literal a call site
        /// SUPPLIES.
        ///
        /// <para><b>MOVED BY D-3b M2, deliberately and under review.</b> At M1 exactly
        /// one composition site supplied a literal — <c>SandboxSimulationSessionInstaller</c>'s
        /// <c>Server</c> — and M1's own note said <i>"M2's client composition will
        /// legitimately move this table; moving it under review is the mechanism, and
        /// moving it silently is what this pin prevents."</i> This is that move, and it
        /// is stated rather than absorbed. Three rows changed and each is a decision:</para>
        /// <list type="bullet">
        /// <item><description><c>SandboxSimulationSessionInstaller|PredictingOwner|3</c>
        /// — NEW. The §C11 role→authority mapping (<c>AuthorityForRole</c>), the
        /// dispatch in <c>Start</c>, and the client composition itself
        /// (<c>InstallPredictingOwner</c>). This is the second authority value ever
        /// supplied by a composition, and it is supplied for the one role §C11 marks ✅.</description></item>
        /// <item><description><c>SandboxSimulationSessionInstaller|Server|1</c> —
        /// unchanged in COUNT and moved in kind: <c>Start</c> no longer names Server
        /// directly, and <c>AuthorityForRole</c>'s fail-closed default now does.</description></item>
        /// <item><description><c>SimulationHostBootstrap|PredictingOwner|3</c> — was 1
        /// (the collider-class switch arm). M2 adds two comparisons, both stand-downs
        /// rather than grants: <c>RegisterAvatar</c> registers a client's avatar for
        /// query resolvability without driving it, and <c>AdoptOfflineAvatars</c> adopts
        /// nothing on a predicting session (§C15.3).</description></item>
        /// </list>
        /// <para>Nothing was removed and no row was weakened — the table still fails on
        /// any literal that appears, moves or vanishes without a milestone saying so.</para>
        ///
        /// <para><b>MOVED AGAIN BY D-3b M4, and exactly one row is added.</b>
        /// <c>OwnerCorrectionSendSystem|Server|1</c> — NEW, and it is a REFUSAL rather than a
        /// grant: the §C16 send side publishes only under an explicit
        /// <c>SimulationAuthority.Server</c> and treats every other value — including the
        /// default an unbound session carries — as not-authoritative. That is §C11's EGRESS
        /// direction (M1's guard is the ingress one: an authoritative session may not register
        /// an <c>IOwnerPredictionPath</c>), and it is the only new authority literal M4
        /// supplies. <c>SandboxSimulationSessionInstaller</c>'s counts are unchanged: M4
        /// registers the send system inside the existing <c>Install</c> arm and names no
        /// further authority value.</para>
        ///
        /// <para><b>MOVED AGAIN BY D-3b ROW 4b, and exactly one COUNT changes.</b>
        /// <c>SimulationHostBootstrap|PredictingOwner|3 → 4</c>. This pin's own message demands
        /// the milestone that adds a composition entry point update it deliberately, so this
        /// paragraph is that milestone doing it.</para>
        ///
        /// <para>The fourth literal is <c>RegisterPredictedOwner</c>'s guard, and — like M2's
        /// two and unlike a grant — <b>it is a REFUSAL</b>: the method that hands the owner's
        /// motor to the movement substeps refuses to run for any authority except
        /// <c>PredictingOwner</c>, fail-closed in the same direction M1's guard is. It is the
        /// exact complement of the two M2 rows above it. Those two are stand-downs — a
        /// <c>PredictingOwner</c> session registers an avatar for query resolvability and adopts
        /// nothing — and this is the one thing M2 deliberately withheld and named as a later
        /// milestone's to claim: <i>"M3 registers the owner's motor together with the
        /// OwnerPredictionController that corrects it"</i>. Row 4b is where that happened, and
        /// the §C15.3 bound is what makes it a separate named door rather than a flag on
        /// <c>RegisterAvatar</c>: D-3b predicts the OWNER's own avatar and nothing else, so a
        /// remote proxy reaching the movement integrator is a compile-time impossibility rather
        /// than an argument at a call site.</para>
        ///
        /// <para>No row is removed, no count falls, and no other file moves — the motor
        /// re-enable, the <c>BindOwner</c> call and OQ-B3's suppression all name ownership and
        /// prediction-path handles rather than authority values.</para>
        ///
        /// <para><b>MOVED AGAIN BY D-3b M5, and exactly one row is ADDED:</b>
        /// <c>Assets/Scripts/Runtime/Core/HealthTombstones.cs|PredictingOwner|1</c>. It is the
        /// single comparison that selects the tombstone retention window from the session's
        /// authority (ruling OQ-B8), and it is a SELECTION rather than a grant: it decides how
        /// long a retired identity stays answerable, never who may predict. The §C11 review is
        /// written out at <see cref="ExpectedAuthorityMembers"/>, whose reflective half fires on
        /// the same change. Nothing else moves — M5's call site in
        /// <c>SimulationHostBootstrap.BindSessionCore</c> passes the authority VARIABLE, so the
        /// <c>SimulationHostBootstrap.cs</c> counts are unchanged, which is itself worth
        /// asserting: a milestone that quietly added a literal there would be widening §C11's
        /// surface.</para>
        /// </summary>
        /// <para><b>MOVED BY D-6/E8, deliberately and under review.</b> Four rows changed, and
        /// every one is the same shape: a site that GATES WORK OFF authority, never one that
        /// grants it. No row supplies a new role, and none lets a non-server predict or commit,
        /// so §C11's Predicts column is untouched.</para>
        /// <list type="bullet">
        /// <item><description><c>ServerOverrunRuntime.cs|Server|1</c> — NEW (E8). The literal is
        /// the fail-closed comparison in the terminal overrun ladder: anything but a live Server
        /// throws.</description></item>
        /// <item><description><c>SimulationHost.cs|Server|1</c> — NEW. The publish seam that feeds
        /// the two E8 members added to <see cref="ExpectedAuthorityMembers"/>: "Only a live server
        /// host may publish authoritative completed ticks." A refusal, not a grant.</description></item>
        /// <item><description><c>BaselineSnapshotSendSystem.cs|Server|1</c> — NEW (D-6). The
        /// baseline sender returns unless it is the authority and not replaying; a client that
        /// sent baselines would be inventing state.</description></item>
        /// <item><description><c>DamageEgressSystems.cs|Server|3 → 4</c> — one more instance of
        /// the guard that file already carries in three places and already documents
        /// ("removal is the authority's act … C-D3-8 pins that this stays load-bearing").</description></item>
        /// </list>
        /// <para><b>MOVED BY THE MENU-JOIN COMPOSITION FIX (2026-08-17), and exactly one COUNT
        /// changes:</b> <c>SandboxSimulationSessionInstaller|PredictingOwner|3 → 4</c>. The bug it
        /// repairs is the reason this pin exists in the direction it does. A build launched with no
        /// command line — i.e. every double-clicked player — resolved <c>LaunchRole.None</c>, whose
        /// §C11 mapping is the fail-closed <c>Server</c>, and <c>Start</c> composed once and never
        /// again. A player who then joined from the MENU stayed composed as an authority: both
        /// <c>PredictionController</c> and <c>BaselineApplier</c> null, so the client applied no
        /// authoritative transform and sat at the instantiate origin while the server had it
        /// correctly on a spawn marker. The new literal is in
        /// <c>EnsureComposedAsPredictingOwner</c>, the idempotent re-composition the join seam
        /// calls, and it is a GRANT — the first one this table has taken since M2 — so it is
        /// spelled out rather than absorbed: it names <c>PredictingOwner</c>, it is reachable ONLY
        /// from <c>NetworkSessionBridge</c>'s <c>SessionRole.Client</c> arm, and Host/Server/menu-host
        /// paths are untouched. §C11's Predicts column is unchanged: the role that may predict is
        /// still exactly the one it always was, and this is the process finally BEING that role
        /// instead of merely being told to join as it. The fail-closed default stays fail-closed —
        /// a process that never joins as a client is still composed <c>Server</c>.</para>
        static readonly string[] ExpectedAuthorityLiterals =
        {
            "Assets/Scripts/Networking/Bootstrap/ServerOverrunRuntime.cs|Server|1",
            "Assets/Scripts/Networking/Simulation/BaselineSnapshotSendSystem.cs|Server|1",
            "Assets/Scripts/Networking/Simulation/OwnerCorrectionSendSystem.cs|Server|1",
            "Assets/Scripts/Networking/Simulation/PooledEntityLifecycleBackend.cs|PredictingOwner|1",
            "Assets/Scripts/Networking/Simulation/PooledEntityLifecycleBackend.cs|Server|1",
            "Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs|PredictingOwner|4",
            "Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs|Server|1",
            // NEW (base-defense launch milestone): TurretBrain.IsFiringAuthority — a
            // REFUSAL like OwnerCorrectionSendSystem's: bound turrets fire only where
            // SessionAuthority == Server; unbound (offline) stays fail-open. Aiming is
            // local everywhere; only Fire is gated.
            "Assets/Scripts/Runtime/AI/TurretBrain.cs|Server|1",
            "Assets/Scripts/Runtime/Core/HealthTombstones.cs|PredictingOwner|1",
            "Assets/Scripts/Runtime/Presentation/CommitAdapterSystem.cs|Server|2",
            "Assets/Scripts/Runtime/Simulation/DamageEgressSystems.cs|Server|4",
            "Assets/Scripts/Runtime/Simulation/OwnerPredictionPathGuard.cs|PredictingOwner|2",
            "Assets/Scripts/Runtime/Simulation/OwnerPredictionPathGuard.cs|Server|1",
            "Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs|PredictingOwner|4",
            // 2 -> 3 (Track-2 breadth milestone): BindSceneAuthoredBaseObjects joins
            // BindSceneAuthoredTurrets — base-object Health binds to the damage egress
            // only where the sim is stepped, closing the five-of-seven never-bound
            // generators/stations the breadth audit found.
            "Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs|Server|3",
            "Assets/Scripts/SimulationUnity/SimulationHost.cs|Server|1"
        };

        [Test]
        public void EveryCompositionEntryPointYieldsServerAuthority()
        {
            // (a) The reflective half: who can be HANDED an authority.
            List<string> members = AuthorityAcceptingMembers();
            Assert.That(members, Is.Not.Empty,
                "the reflective enumeration found nothing at all — the inventory would " +
                "then pass vacuously, which is the failure mode this test exists for");
            Assert.That(
                members,
                Is.EqualTo(new List<string>(ExpectedAuthorityMembers)),
                "the set of members that accept a SimulationAuthority has moved. A NEW " +
                "composition entry point must be reviewed against §C11 before it lands " +
                "— update this pin deliberately, in the milestone that adds the entry " +
                "point, never as a drive-by. Found:\n  " + string.Join("\n  ", members.ToArray()));

            // (b) The source half: who SUPPLIES a literal authority value. Reflection
            // cannot see a call site's constant; this is the declared degradation §3.1
            // allows, recorded at the site rather than left implicit.
            List<string> literals = AuthorityLiteralSites();
            Assert.That(literals, Is.Not.Empty,
                "the source scan found nothing — check the scan root before trusting it");
            Assert.That(
                literals,
                Is.EqualTo(new List<string>(ExpectedAuthorityLiterals)),
                "a SimulationAuthority literal appeared, moved or vanished in shipping " +
                "code. Found:\n  " + string.Join("\n  ", literals.ToArray()));

            // (c) And the property those two tables exist to protect. THE NAME OF THIS
            // TEST DATES FROM M1, when Server was the only literal any composition
            // supplied; D-3b M2 added the client composition, which supplies
            // PredictingOwner. The pre-declared name is kept — renaming an acceptance
            // test churns the ledger it is named in — and this paragraph is the
            // correction rather than a silent drift.
            //
            // The invariant that actually matters survives the change and is stated over
            // the whole enum, so it is total rather than a spot check: exactly one
            // authority may carry a prediction path, and it is the one the client
            // composition supplies.
            foreach (SimulationAuthority authority in
                     (SimulationAuthority[])Enum.GetValues(typeof(SimulationAuthority)))
                Assert.That(
                    OwnerPredictionPathGuard.MayCarryPredictionPath(authority),
                    Is.EqualTo(authority == SimulationAuthority.PredictingOwner),
                    "§C11's Predicts column is ✅ for exactly one role");

            // (d) The composition side of the same fact, so the two tables above cannot
            // both be updated into agreement with a wrong tree: every process role that
            // OWNS the simulation composes an authority §C11 marks ❌, and only the pure
            // client composes the ✅ one.
            foreach (Tarsiege.Networking.LaunchRole role in
                     (Tarsiege.Networking.LaunchRole[])Enum.GetValues(
                         typeof(Tarsiege.Networking.LaunchRole)))
            {
                SimulationAuthority composed =
                    Tarsiege.Networking.SandboxSimulationSessionInstaller
                        .AuthorityForRole(role);
                Assert.That(
                    OwnerPredictionPathGuard.MayCarryPredictionPath(composed),
                    Is.EqualTo(role == Tarsiege.Networking.LaunchRole.Client),
                    "role " + role + " composes " + composed + ", which disagrees with " +
                    "§C11's Predicts column for that role");
            }
        }

        // ------------------------------------------------------------------ marker

        /// <summary>
        /// <b>THE M1 PIN, FLIPPED BY M3 — and the flip was designed at M1.</b> M1 landed this
        /// as <c>TheMarkerHasNoImplementorOutsideTestsUntilTheControllerLands</c> with the
        /// stated succession: <i>"M3's OwnerPredictionController is the first and only
        /// production implementor, and it arrives with this pin updated to name it."</i> This
        /// is that update, under the pre-declared name from the M1 hand-back
        /// (<c>TheMarkerHasExactlyOneImplementorOutsideTests</c>), and it is a STRENGTHENING
        /// rather than a relaxation: "none" became "exactly this one, by name", so a second
        /// implementor still fails — <i>a second prediction path is a stop, not a
        /// feature</i> — and so does a DIFFERENT one.
        /// </summary>
        [Test]
        public void TheMarkerHasExactlyOneImplementorOutsideTests()
        {
            var production = new List<string>();
            var inTests = new List<string>();

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (!name.StartsWith("Tarsiege", StringComparison.Ordinal)) continue;

                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException loaded) { types = loaded.Types; }

                foreach (Type type in types)
                {
                    if (type == null) continue;
                    if (type.IsInterface) continue;
                    if (!typeof(IOwnerPredictionPath).IsAssignableFrom(type)) continue;
                    if (name.Contains("Tests")) inTests.Add(name + "|" + type.FullName);
                    else production.Add(name + "|" + type.FullName);
                }
            }

            // Non-vacuity first: this fixture's own double must be visible, or the scan
            // proves nothing about the production half below.
            Assert.That(inTests, Is.Not.Empty,
                "the reflective scan cannot see this fixture's own PlantedPredictionPath " +
                "— it is measuring nothing, and the production assertion below would " +
                "pass for the wrong reason");

            Assert.That(
                production,
                Is.EqualTo(new List<string>
                {
                    "Tarsiege.Runtime|Tarsiege.OwnerPredictionController"
                }),
                "EXACTLY ONE production implementor, named. M1 landed the marker and the " +
                "guard and nothing that implements it; M3's OwnerPredictionController is " +
                "the first and only production implementor. A second one is a stop, not a " +
                "feature — and so is this one moving assembly, because the §C11 guard is " +
                "written against the Runtime/Networking pair. Found:\n  " +
                string.Join("\n  ", production.ToArray()));

            // The pin is about a TYPE, so it is only worth anything if that type is really
            // the thing the session registers. Two facts make it so, and both are cheap:
            // the controller is an ISimSystem (it can enter a pipeline at all) and the guard
            // recognises an instance of it as a prediction path (it cannot enter an
            // authoritative one).
            Assert.That(
                typeof(ISimSystem).IsAssignableFrom(typeof(OwnerPredictionController)),
                Is.True,
                "a prediction path that is not a pipeline system could never be registered, " +
                "and the guard standing at the registration seam would govern nothing");
            Assert.Throws<HostNeverPredictsException>(
                () => OwnerPredictionPathGuard.VerifyRegistrationOrThrow(
                    SimulationAuthority.Server,
                    new OwnerPredictionController(
                        SimulationHostBootstrap.OwnerPredictionSystemId)),
                "the REAL controller, not merely this fixture's double, must be refused by " +
                "an authoritative session");
        }

        // ------------------------------------------------------------------ helpers

        static List<string> AuthorityAcceptingMembers()
        {
            var wanted = new HashSet<string> { "Tarsiege.Runtime", "Tarsiege.Networking" };
            Type authority = typeof(SimulationAuthority);
            const BindingFlags Flags =
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly;

            var found = new List<string>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string assemblyName = assembly.GetName().Name;
                if (!wanted.Contains(assemblyName)) continue;

                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException loaded) { types = loaded.Types; }

                foreach (Type type in types)
                {
                    if (type == null) continue;
                    foreach (MethodInfo method in type.GetMethods(Flags))
                        if (Accepts(method, authority))
                            found.Add(assemblyName + "|" + type.FullName + "." + method.Name);
                    foreach (ConstructorInfo constructor in type.GetConstructors(Flags))
                        if (Accepts(constructor, authority))
                            found.Add(assemblyName + "|" + type.FullName + "..ctor");
                }
            }

            found.Sort(StringComparer.Ordinal);
            return found;
        }

        static bool Accepts(MethodBase member, Type parameterType)
        {
            ParameterInfo[] parameters = member.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
                if (parameters[i].ParameterType == parameterType) return true;
            return false;
        }

        static readonly Regex AuthorityToken =
            new Regex(@"SimulationAuthority\.([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled);
        static readonly Regex BlockComment =
            new Regex(@"/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);

        static List<string> AuthorityLiteralSites()
        {
            string scripts = Path.Combine(Application.dataPath, "Scripts");
            Assert.That(Directory.Exists(scripts), Is.True,
                "the shipping-script root moved; the scan below would report an empty " +
                "inventory and pass for the wrong reason");

            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (string file in
                     Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories))
            {
                string relative =
                    "Assets/Scripts/" +
                    file.Substring(scripts.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                        .Replace(Path.DirectorySeparatorChar, '/');

                foreach (Match match in AuthorityToken.Matches(StripComments(File.ReadAllText(file))))
                {
                    string key = relative + "|" + match.Groups[1].Value;
                    counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            }

            var rows = new List<string>();
            foreach (KeyValuePair<string, int> entry in counts)
                rows.Add(entry.Key + "|" + entry.Value);
            return rows;
        }

        /// <summary>
        /// Comments are stripped so the pin above tracks CODE. Without this, editing a
        /// doc comment that mentions an authority by name would fail an unrelated
        /// milestone's gate — a gate that cries wolf is a gate that gets loosened.
        /// </summary>
        static string StripComments(string source)
        {
            string withoutBlocks = BlockComment.Replace(source, string.Empty);
            var kept = new List<string>();
            foreach (string line in withoutBlocks.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                int slashes = line.IndexOf("//", StringComparison.Ordinal);
                kept.Add(slashes >= 0 ? line.Substring(0, slashes) : line);
            }
            return string.Join("\n", kept.ToArray());
        }
    }
}
