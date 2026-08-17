using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// THE POWER-FILING STRAND — a generator whose team changes mid-life used to power the
    /// base it had left, forever.
    ///
    /// <para><b>The defect, exactly.</b> <c>PowerNetwork.Register</c> files a generator in
    /// the list for <c>generator.Team</c>, which forwards to <c>Health.team</c>.
    /// <c>Unregister</c> then re-read <c>generator.Team</c> and removed from THAT list. The
    /// two agree only while the team never moves. <c>Health.team</c> is a <c>SimState</c>
    /// byte inside baseline component 3 — every peer is handed the authority's value on
    /// every full and every masked delta — so the moment a rebalance, a team switch or a
    /// restore moved it, <c>Unregister</c> asked the WRONG list, <c>List.Remove</c> returned
    /// false, no recompute was broadcast, and the generator stayed in its old team's list
    /// for the life of the process. That base reads as powered with a destroyed generator
    /// holding it up: force fields stay solid, turrets stay hot, and nothing anywhere
    /// reports an error.</para>
    ///
    /// <para><b>The fix has two halves and this fixture pins both.</b> The filing is now
    /// authoritative — <c>Unregister</c> removes from where the generator ACTUALLY is, so
    /// the strand is unreachable even if every event were missed — and
    /// <c>Generator</c> subscribes to <c>Health.TeamChanged</c> so the two bases recompute
    /// at the moment of the change rather than whenever the object happens to be destroyed.
    /// The event half is the wave-1 seam and carries ZERO protocol atoms: the byte was
    /// already on the wire and nobody was listening to it.</para>
    /// </summary>
    [TestFixture]
    public sealed class PowerNetworkTeamChangeTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();
        readonly List<Component> _enabled = new List<Component>();

        /// <summary>
        /// <c>PowerNetwork</c> keeps its registrations in a private static dictionary reset
        /// by <c>RuntimeInitializeOnLoadMethod</c>, which never fires in EditMode. Cleared
        /// before AND after, so this fixture neither inherits residue from another test nor
        /// leaves any — the same isolation
        /// <c>L2SceneAuthoredBaseObjectBindingTests</c> established, and for the same
        /// reason: without it these assertions are coin flips.
        /// </summary>
        static void ResetPowerNetwork()
        {
            FieldInfo field = typeof(PowerNetwork).GetField(
                "Generators", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null,
                "PowerNetwork.Generators is gone or renamed; this fixture's isolation " +
                "depended on it and would now be silently sharing state with every other " +
                "test that builds a generator");
            (field.GetValue(null) as IDictionary)?.Clear();
        }

        [SetUp]
        public void SetUp() => ResetPowerNetwork();

        [TearDown]
        public void TearDown()
        {
            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            for (int i = _cleanup.Count - 1; i >= 0; i--)
                if (_cleanup[i] != null) Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
            ResetPowerNetwork();
        }

        // ------------------------------------------- the EditMode lifecycle seam

        /// <summary>
        /// EDIT MODE RUNS NEITHER <c>Awake</c> NOR <c>OnEnable</c>. Without this,
        /// <c>Health.Current</c> is 0 (so the generator is born dead),
        /// <c>Generator._health</c> is null (so <c>Generator.Team</c> answers Neutral) and
        /// <c>PowerNetwork.Register</c> is never called at all — a fixture that would
        /// assert loudly about an empty registry. A FIXTURE concession, never a production
        /// claim; both callbacks are idempotent by construction.
        /// </summary>
        void EnableInEditMode(Component component)
        {
            Invoke(component, "Awake");
            Invoke(component, "OnEnable");
            _enabled.Add(component);
        }

        void DisableInEditMode(Component component)
        {
            Invoke(component, "OnDisable");
            _enabled.Remove(component);
        }

        static void Invoke(Component component, string method)
        {
            MethodInfo info = component.GetType().GetMethod(
                method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null && info.GetParameters().Length == 0)
                info.Invoke(component, null);
        }

        GameObject New(string name)
        {
            var go = new GameObject(name);
            _cleanup.Add(go);
            return go;
        }

        /// <summary>
        /// A live generator, assembled in the order the scene path assembles one: Health
        /// configured and enabled FIRST, because <c>Generator.Awake</c> caches it and
        /// <c>Generator.OnEnable</c> files the generator under <c>_health.team</c>.
        /// </summary>
        Generator MakeGenerator(string name, Team team, out Health health)
        {
            GameObject go = New(name);
            health = go.AddComponent<Health>();
            health.maxHealth = 300f;
            health.team = team;
            health.category = HealthCategory.BaseObject;
            health.destroyOnDeath = false;
            health.displayName = name;
            EnableInEditMode(health);

            var generator = go.AddComponent<Generator>();
            EnableInEditMode(generator);
            return generator;
        }

        /// <summary>
        /// The authority's answer arriving on a peer — the ONLY thing that raises
        /// <c>Health.TeamChanged</c>. Captured then edited, so <c>MaxHealthAtCapture</c>
        /// matches bit for bit and the restore's config check passes for the right reason.
        /// </summary>
        static void ReplicateTeam(Health health, Team team)
        {
            HealthState state = health.CaptureSimulationState();
            state.Team = (byte)team;
            health.RestoreSimulationState(state);
        }

        // ------------------------------------------------------------ the strand

        [Test]
        public void AGeneratorThatChangesTeamPowersTheNewBaseAndDarkensTheOld()
        {
            Generator generator = MakeGenerator("PNAlphaGen", Team.Alpha, out Health health);

            Assert.That(health.IsAlive, Is.True,
                "the generator is dead before the test starts — EnableInEditMode is no " +
                "longer driving Health.Awake, and everything below measures a dark base");
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True);
            Assert.That(PowerNetwork.IsPowered(Team.Beta), Is.False,
                "Beta has no generator yet, or the assertion after the switch proves nothing");

            ReplicateTeam(health, Team.Beta);

            Assert.That(generator.Team, Is.EqualTo(Team.Beta),
                "Generator.Team forwards to Health.team; if this failed the restore did not " +
                "land and the rest of the test is about the wrong subject");
            Assert.That(PowerNetwork.IsPowered(Team.Beta), Is.True,
                "the generator changed sides and its new base is still dark — " +
                "Generator is not subscribed to Health.TeamChanged, so PowerNetwork was " +
                "never told and the new base has a generator it cannot see");
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.False,
                "the old base is still powered by a generator that no longer belongs to " +
                "it. Every force field on that base stays solid with nothing holding it up.");
        }

        [Test]
        public void TheTeamChangeIsBroadcastToBothBases()
        {
            Generator unused = MakeGenerator("PNBroadcastGen", Team.Alpha, out Health health);
            Assert.That(unused, Is.Not.Null);

            var observed = new List<string>();
            Action<Team, bool> onPower = (team, powered) =>
                observed.Add(team + ":" + powered);
            GameEvents.PowerChanged += onPower;
            try
            {
                observed.Clear();
                ReplicateTeam(health, Team.Beta);

                // PoweredObject, ForceField and FlagShieldVisual all REACT rather than
                // poll, so a recomputed-but-silent power state darkens nothing at all.
                Assert.That(observed, Does.Contain("Alpha:False"),
                    "the base that LOST the generator was never told");
                Assert.That(observed, Does.Contain("Beta:True"),
                    "the base that GAINED the generator was never told");
            }
            finally
            {
                GameEvents.PowerChanged -= onPower;
            }
        }

        [Test]
        public void ARestoreThatRepeatsTheCurrentTeamBroadcastsNothing()
        {
            Generator unused = MakeGenerator("PNIdempotentGen", Team.Alpha, out Health health);
            Assert.That(unused, Is.Not.Null);

            var observed = new List<string>();
            Action<Team, bool> onPower = (team, powered) =>
                observed.Add(team + ":" + powered);
            GameEvents.PowerChanged += onPower;
            try
            {
                observed.Clear();
                ReplicateTeam(health, Team.Alpha);

                Assert.That(observed, Is.Empty,
                    "a delta that repeated the current team produced a power broadcast. " +
                    "Health raises TeamChanged only on an actual change and Refile is " +
                    "silent when nothing moved; at 60 Hz a spurious raise here flickers " +
                    "every force field, turret and HUD element that listens.");
            }
            finally
            {
                GameEvents.PowerChanged -= onPower;
            }
        }

        // ------------------- the filing half, proved WITHOUT the event (the planted fault)

        /// <summary>
        /// <b>THE HALF THAT MUST HOLD EVEN IF THE EVENT NEVER FIRES.</b>
        ///
        /// <para><c>Health.TeamChanged</c> is raised by <c>RestoreSimulationState</c> and
        /// nowhere else, so a server-side write straight to <c>Health.team</c> — which is
        /// what <c>PlayerAvatar.SetTeam</c> does, and what any future authority-side
        /// rebalance would do — moves the team with NO notification at all. This test writes
        /// the field directly, deliberately bypassing the listener, and then asserts the
        /// unregister still cleans up correctly. That is the difference between a fix and a
        /// patch: the listener makes the recompute PROMPT, the filing makes the strand
        /// IMPOSSIBLE.</para>
        ///
        /// <para>Against the old code this is the reproduction: <c>OnDisable</c> asked
        /// Beta's list for a generator sitting in Alpha's, removed nothing, broadcast
        /// nothing, and left Alpha powered by a component whose GameObject was about to be
        /// destroyed.</para>
        /// </summary>
        [Test]
        public void AnUnannouncedTeamChangeStillUnregistersFromTheListItIsActuallyIn()
        {
            Generator generator = MakeGenerator("PNSilentGen", Team.Alpha, out Health health);
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True);

            // The bypass, stated: no restore, no event, no listener. Just the field.
            health.team = Team.Beta;
            Assert.That(generator.Team, Is.EqualTo(Team.Beta));

            DisableInEditMode(generator);

            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.False,
                "the generator is gone from the world and Alpha is still powered by it. " +
                "Unregister looked up the LIVE team (Beta) and removed from Beta's list, " +
                "while the generator sat in Alpha's — the strand this fixture exists for.");
            Assert.That(PowerNetwork.IsPowered(Team.Beta), Is.False,
                "and it must not have been left in the new team's list either");
        }

        [Test]
        public void TheOrdinaryRegisterUnregisterCycleIsUnchanged()
        {
            // The negative control. A fix that made the team-change case work by breaking
            // the ninety-nine percent case would pass every assertion above.
            Generator generator = MakeGenerator("PNPlainGen", Team.Alpha, out Health health);
            Assert.That(health.IsAlive, Is.True);
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True);

            DisableInEditMode(generator);
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.False);

            EnableInEditMode(generator);
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True,
                "re-enabling must re-file; a scene object can be disabled and re-enabled " +
                "many times in one match");
        }
    }
}
