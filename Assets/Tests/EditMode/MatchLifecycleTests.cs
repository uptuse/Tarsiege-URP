using System.IO;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// BOT_PLAN.md T1.6 and the profile half of T1.7: a match must be able to START with no
    /// human in the process, and a run with no human must not write the human's profile.
    ///
    /// <para><c>MatchTests</c> covers the rules; this covers the <b>lifecycle</b> — who is
    /// allowed to start a match and what an unattended one is allowed to touch.
    /// <c>MatchDirector</c> is a MonoBehaviour, so these build one in a bare scene; nothing
    /// here needs play mode, because start and end are direct calls and only the clock lives
    /// in <c>Update</c>.</para>
    ///
    /// <para>What is deliberately NOT claimed here: that a full CTF loop runs to completion
    /// unattended. That needs flags, stands, carriers and a ticking clock, which is a PlayMode
    /// or two-process claim. What is proved is the gap that made it impossible — the match
    /// never started at all.</para>
    /// </summary>
    public class MatchLifecycleTests
    {
        sealed class RemoteClientAuthority : IMatchAuthority
        {
            public bool IsAuthority => false;
            public bool IsNetworked => true;
        }

        GameObject _host;
        MatchDirector _director;
        ProgressionHooks _hooks;
        string _profilePath;
        string _settingsPath;

        /// <summary>
        /// Runs Unity's lifecycle callbacks by hand.
        ///
        /// <para><b>EditMode does not call them.</b> MonoBehaviour messages only fire in play
        /// mode unless the type carries <c>[ExecuteAlways]</c>, and neither
        /// <c>MatchDirector</c> nor <c>ProgressionHooks</c> does. <c>MatchDirector._core</c> is
        /// built in <c>Awake</c>, so a component straight out of <c>AddComponent</c> has a null
        /// core and throws from every member; <c>ProgressionHooks.Instance</c> is set there too,
        /// so <c>Award</c> would silently no-op and the fixture's own control would prove
        /// nothing.</para>
        ///
        /// <para>This is a fixture fact, NOT production fragility: in a scene, <c>Awake</c>
        /// always precedes the first frame, and a MonoBehaviour with null fields before it has
        /// run is the ordinary state of the world. Adding null guards to the director to make
        /// this fixture work would be defending against a state the product cannot reach.</para>
        ///
        /// <para>Called in pairs — Awake/OnEnable up, OnDisable/OnDestroy down — because
        /// <c>OnEnable</c> takes GameEvents subscriptions and domain reload is disabled, so a
        /// fixture that skips the teardown half leaks a dead subscriber into the next test.</para>
        /// </summary>
        static void Lifecycle(Component target, params string[] methods)
        {
            if (target == null) return;
            foreach (string method in methods)
            {
                System.Reflection.MethodInfo info = target.GetType().GetMethod(
                    method,
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic);
                Assert.That(info, Is.Not.Null,
                    target.GetType().Name + "." + method + " was renamed or removed; this "
                    + "fixture drives the lifecycle by hand and has to be told.");
                info.Invoke(target, null);
            }
        }

        [SetUp]
        public void SetUp()
        {
            TeamRoster.Reset();
            LocalPlayerContext.Reset();
            MatchAuthority.Reset();

            // Never the real profile: OnMatchEnded is one of the paths under test and its
            // whole point is that it can write to disk. Same fixture shape as ProgressionTests.
            _profilePath = Path.Combine(Path.GetTempPath(),
                "tarsiege_match_lifecycle_" + System.Guid.NewGuid().ToString("N") + ".json");
            ProfileStore.OverridePath = _profilePath;
            ProfileStore.ResetCache();

            // Pin the rules too. StartMatch reads SettingsStore.Current, and a developer's
            // saved time limit is not something a lifecycle test should depend on: the path
            // does not exist, so the store falls back to its defaults.
            _settingsPath = Path.Combine(Path.GetTempPath(),
                "tarsiege_match_lifecycle_settings_" + System.Guid.NewGuid().ToString("N") + ".json");
            SettingsStore.OverridePath = _settingsPath;
            SettingsStore.ResetCache();

            _host = new GameObject("MatchLifecycleHost");
            _hooks = _host.AddComponent<ProgressionHooks>();
            _director = _host.AddComponent<MatchDirector>();
            _director.autoStart = true;

            // Hooks first: MatchDirector.Awake seeds the spawn epoch and OnEnable reads world
            // power, and the awarder must already be Instance-bound before any of it runs.
            Lifecycle(_hooks, "Awake", "OnEnable");
            Lifecycle(_director, "Awake", "OnEnable");
        }

        [TearDown]
        public void TearDown()
        {
            // Down in the mirror order, and before the object dies — DestroyImmediate does not
            // call OnDestroy in EditMode either, so the GameEvents subscriptions taken in
            // OnEnable would otherwise outlive this test with domain reload disabled.
            Lifecycle(_director, "OnDisable", "OnDestroy");
            Lifecycle(_hooks, "OnDisable", "OnDestroy");

            if (_host != null) Object.DestroyImmediate(_host);
            _host = null;
            _director = null;
            _hooks = null;

            ProfileStore.OverridePath = null;
            ProfileStore.ResetCache();
            if (File.Exists(_profilePath)) File.Delete(_profilePath);

            SettingsStore.OverridePath = null;
            SettingsStore.ResetCache();
            if (File.Exists(_settingsPath)) File.Delete(_settingsPath);

            TeamRoster.Reset();
            LocalPlayerContext.Reset();
            MatchAuthority.Reset();
            SpawnAllocator.Reset(0UL);
        }

        static ulong Bot(uint index) => TeamRoster.BotParticipantId + index;

        // ------------------------------------------------------------------ zero-human start

        /// <summary>
        /// THE T1.6 GATE. Auto-start used to hang off <c>GameEvents.PlayerSpawned</c>, which is
        /// raised only by an avatar's own owner — so a dedicated server, which owns no
        /// presentation, sat in Briefing forever however many bots or load-driver clients
        /// joined. Roster admission is the trigger every participant passes through.
        /// </summary>
        [Test]
        public void AMatchStartsWithNoHumanPresent()
        {
            Assert.That(_director.MatchRunning, Is.False, "Nothing has joined yet.");
            Assert.That(MatchDirector.HasLocalHuman, Is.False);

            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);

            Assert.That(_director.MatchRunning, Is.True);
            Assert.That(_director.Core.State, Is.EqualTo(MatchState.Active));
            Assert.That(TeamRoster.HasHuman, Is.False,
                "…and it started without one, which is the whole claim.");
        }

        [Test]
        public void AWholeBotRosterStartsExactlyOneMatch()
        {
            TeamRoster.Admit(Bot(0), ParticipantKind.Bot);
            ulong seedAfterFirst = _director.MatchSeed;

            for (uint i = 1; i < 16; i++) TeamRoster.Admit(Bot(i), ParticipantKind.Bot);

            Assert.That(_director.MatchRunning, Is.True);
            Assert.That(_director.MatchSeed, Is.EqualTo(seedAfterFirst),
                "A second StartMatch would advance the match ordinal and re-seed. Fifteen "
                + "more joins must not restart the match fifteen more times.");
            Assert.That(TeamRoster.CountOf(Team.Alpha), Is.EqualTo(8));
            Assert.That(TeamRoster.CountOf(Team.Beta), Is.EqualTo(8));
        }

        /// <summary>
        /// Match state mutates only under authority (root contract, §C11). Admission on a
        /// remote client is an ordinary thing that happens — it must change nothing.
        /// </summary>
        [Test]
        public void ARemoteClientDoesNotStartTheMatch()
        {
            MatchAuthority.Set(new RemoteClientAuthority());

            TeamRoster.Admit(Bot(0), ParticipantKind.Bot);

            Assert.That(_director.MatchRunning, Is.False);
            Assert.That(_director.Core.State, Is.EqualTo(MatchState.Briefing));
        }

        [Test]
        public void AutoStartOffMeansTheRosterDoesNotDecide()
        {
            _director.autoStart = false;

            TeamRoster.Admit(Bot(0), ParticipantKind.Bot);

            Assert.That(_director.MatchRunning, Is.False,
                "A lobby or a rules editor still owns the start when auto-start is off.");
        }

        // ------------------------------------------------------------------ profile policy

        /// <summary>
        /// The control. Without it, "an unattended match awarded nothing" would also pass in a
        /// fixture where nothing could award anything — the false green this whole file exists
        /// to avoid.
        /// </summary>
        [Test]
        public void ProgressionIsLiveInThisFixture()
        {
            int before = ProfileStore.Current.xp;

            ProgressionHooks.Award(37, "fixture control");

            Assert.That(ProfileStore.Current.xp, Is.EqualTo(before + 37),
                "If this fails the two refusal tests below prove nothing.");
        }

        /// <summary>
        /// THE T1.7 GATE, profile half. <c>ViewTeam</c> falls back to Alpha when nothing is
        /// bound — a HUD needs an answer — so an unattended bot match, a load-driver fleet or
        /// an overnight soak would otherwise credit Alpha's win to whichever human last played
        /// on this machine, and <c>ProfileStore.Save</c> would put it on disk.
        /// </summary>
        [Test]
        public void AnUnattendedMatchEndAwardsNoProgression()
        {
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);
            Assert.That(_director.MatchRunning, Is.True);

            int xpBefore = ProfileStore.Current.xp;
            int raidsBefore = ProfileStore.Current.raidsCompleted;

            _director.EndMatch();

            Assert.That(_director.Core.State, Is.EqualTo(MatchState.Ended),
                "The match really did end — the refusal is about the profile, not the match.");
            Assert.That(ProfileStore.Current.xp, Is.EqualTo(xpBefore),
                "A run with nobody at the keyboard may not award XP.");
            Assert.That(ProfileStore.Current.raidsCompleted, Is.EqualTo(raidsBefore),
                "…nor record a personal best against a human's name.");
        }

        // ------------------------------------------------------------------ the match LOOP
        //
        // Adversarial review F4, launch-blocking. Every StartMatch/RestartMatch caller was a
        // human surface — MenuScreen, PauseScreen, the playtest bridge — and a headless server
        // build contains none of them. So a dedicated server played exactly ONE match, hit its
        // cap target, and idled forever with a full lobby and a stopped clock. A soak or a
        // scale capture would have measured the first match and then measured nothing, while
        // still producing a file that looked like a result.
        //
        // These drive TickAuthority directly. That is the point of it existing: a lifecycle
        // that only advances when Unity calls Update is a lifecycle no test can watch stall.

        /// <summary>Runs the authority forward in fixed steps, as Update would.</summary>
        void Advance(float seconds, float dt = 0.5f)
        {
            for (float t = 0f; t < seconds; t += dt) _director.TickAuthority(dt);
        }

        [Test]
        public void AnUnattendedServerStartsTheNextMatchAfterTheIntermission()
        {
            _director.intermissionSeconds = 5f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);
            ulong firstSeed = _director.MatchSeed;

            _director.EndMatch();

            Assert.That(_director.IntermissionPending, Is.True,
                "The end of an unattended match must schedule the next one.");
            Assert.That(_director.MatchRunning, Is.False);

            Advance(3f);
            Assert.That(_director.MatchRunning, Is.False, "The intermission is not over yet.");

            Advance(4f);

            Assert.That(_director.MatchRunning, Is.True,
                "A dedicated server must play match two. Before F4 it idled here forever.");
            Assert.That(_director.IntermissionPending, Is.False);
            Assert.That(_director.MatchSeed, Is.Not.EqualTo(firstSeed),
                "Match two is a new deterministic epoch, not a replay of match one.");
        }

        [Test]
        public void TheLoopKeepsGoingForMatchThreeAndBeyond()
        {
            _director.intermissionSeconds = 1f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);

            var seeds = new System.Collections.Generic.List<ulong> { _director.MatchSeed };
            for (int match = 0; match < 3; match++)
            {
                _director.EndMatch();
                Advance(2f);
                Assert.That(_director.MatchRunning, Is.True, "Stalled after match " + (match + 1));
                seeds.Add(_director.MatchSeed);
            }

            Assert.That(seeds, Is.Unique, "Every match must get its own spawn epoch.");
        }

        /// <summary>
        /// The regression the loop must not cause. With somebody watching, the results screen
        /// is theirs and so is the decision to play again — a world reset under an open
        /// results screen would be worse than the stall this fixes.
        /// </summary>
        [Test]
        public void AWatchedMatchDoesNotRestartItself()
        {
            _director.intermissionSeconds = 1f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);

            // Stand in for a bound local player without building a whole avatar: the policy
            // reads the binding, and an empty GameObject with a PlayerAvatar is all the
            // binding holds. Done AFTER the match starts, so the start path is unaffected.
            var human = new GameObject("LocalHumanStandIn");
            try
            {
                LocalPlayerContext.Set(human.AddComponent<PlayerAvatar>());
                Assert.That(MatchDirector.HasLocalHuman, Is.True);

                _director.EndMatch();

                Assert.That(_director.IntermissionPending, Is.False);
                Advance(5f);
                Assert.That(_director.MatchRunning, Is.False,
                    "A human's results screen owns the next match, not the loop.");
            }
            finally
            {
                Object.DestroyImmediate(human);
            }
        }

        [Test]
        public void AnEmptyServerWaitsForAParticipantRatherThanLoopingForNobody()
        {
            _director.intermissionSeconds = 1f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            Assert.That(_director.MatchRunning, Is.True);

            TeamRoster.Release(Bot(0));
            _director.EndMatch();

            Assert.That(_director.IntermissionPending, Is.False,
                "Looping matches for an empty server burns a machine to simulate nobody.");
            Advance(5f);
            Assert.That(_director.MatchRunning, Is.False);

            // …and the next arrival is greeted with a match, not with a lobby that never ends.
            TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);
            Assert.That(_director.MatchRunning, Is.True);
        }

        [Test]
        public void AParticipantArrivingMidIntermissionDoesNotCutItShort()
        {
            _director.intermissionSeconds = 5f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            _director.EndMatch();
            Assert.That(_director.IntermissionPending, Is.True);

            TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);

            Assert.That(_director.MatchRunning, Is.False,
                "Restarting the world under everyone already waiting is not an improvement.");
            Assert.That(_director.IntermissionPending, Is.True);

            Advance(6f);
            Assert.That(_director.MatchRunning, Is.True);
        }

        /// <summary>
        /// E8's terminal overrun ladder aborts a server that is failing. A failing server must
        /// stay down — looping it back into another match is how a soak turns one fault into
        /// an hour of them.
        /// </summary>
        [Test]
        public void AnAbortedMatchDoesNotScheduleAnother()
        {
            _director.intermissionSeconds = 1f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);

            bool aborted = _director.TryAbort(
                new Tarsiege.Simulation.SimTick(1UL), "server_overrun_abort", out _);

            Assert.That(aborted, Is.True);
            Assert.That(_director.IntermissionPending, Is.False);
            Advance(5f);
            Assert.That(_director.MatchRunning, Is.False);
        }

        [Test]
        public void TheLoopCanBeTurnedOff()
        {
            _director.loopUnattendedMatches = false;
            _director.intermissionSeconds = 1f;
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);

            _director.EndMatch();

            Assert.That(_director.IntermissionPending, Is.False);
            Advance(5f);
            Assert.That(_director.MatchRunning, Is.False);
        }

        [Test]
        public void ARemoteClientNeverSchedulesAMatch()
        {
            TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
            Assert.That(_director.MatchRunning, Is.True);

            MatchAuthority.Set(new RemoteClientAuthority());
            Advance(60f);

            Assert.That(_director.IntermissionPending, Is.False);
            Assert.That(_director.Core.Elapsed, Is.Zero,
                "A client's frames must not advance the match clock either.");
        }

        [Test]
        public void HasLocalHumanFollowsTheBindingNotTheRoster()
        {
            TeamRoster.Admit(TeamRoster.LocalHumanParticipantId, ParticipantKind.Human);

            Assert.That(TeamRoster.HasHuman, Is.True);
            Assert.That(MatchDirector.HasLocalHuman, Is.False,
                "A dedicated server hosting sixteen humans still has no profile to write. The "
                + "question is whose keyboard THIS process is at, and only the local binding "
                + "answers it.");
        }
    }
}
