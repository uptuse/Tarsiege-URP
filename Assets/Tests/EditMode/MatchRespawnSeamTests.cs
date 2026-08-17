using System.IO;
using NUnit.Framework;
using Tarsiege;
using Tarsiege.Networking;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// THE MATCH-START RESPAWN SEAM — <see cref="IAuthoritativeMatchRespawn"/>.
    ///
    /// <para><b>The gap this covers.</b> <c>MatchWorldReset</c> healed the base, cleared the
    /// deployables and reseeded the spawn epoch, and then refused to move anybody in a session
    /// — correctly, because §C11 forbids presentation from teleporting a networked body, and
    /// nothing was listening on the other side of that refusal. So match two of an unattended
    /// server began with a repaired map and every player standing wherever the horn caught
    /// them. These tests pin the seam that closes it: Runtime ASKS, the authority PERFORMS,
    /// and a peer that is not the authority is refused.</para>
    ///
    /// <para><b>What is deliberately NOT claimed here.</b> That a real networked player is
    /// physically moved. That needs a live NGO session and two processes, and belongs to the
    /// two-process lane — host mode is developer convenience, never evidence
    /// (Assets/Scripts/Networking/CLAUDE.md). What is proved is the whole of the seam's
    /// contract: who is asked, with what, when, who refuses, and that the offline path is
    /// untouched and cannot double-fire.</para>
    /// </summary>
    public class MatchRespawnSeamTests
    {
        // ------------------------------------------------------------------ fixture doubles

        /// <summary>A live session this process is the server for.</summary>
        sealed class ServerAuthority : IMatchAuthority
        {
            public bool IsAuthority => true;
            public bool IsNetworked => true;
        }

        sealed class RemoteClientAuthority : IMatchAuthority
        {
            public bool IsAuthority => false;
            public bool IsNetworked => true;
        }

        /// <summary>
        /// Records what the seam was asked, and answers whatever the test tells it to. The
        /// production implementor is <see cref="NetworkMatchRespawn"/> and needs a live
        /// <c>NetworkManager</c>; the CONTRACT does not, which is the reason the seam is an
        /// interface at all.
        /// </summary>
        sealed class RecordingRespawn : IAuthoritativeMatchRespawn
        {
            public int Calls;
            public ulong LastSeed;
            public string LastReason;

            /// <summary>What the fake claims to have moved when it accepts.</summary>
            public int Repositioned = 3;

            /// <summary>False makes it a refusal — the "not the authority" answer.</summary>
            public bool Accepts = true;

            public bool TryRespawnAll(ulong matchSeed, string reasonCode,
                                      out MatchRespawnReceipt receipt)
            {
                Calls++;
                LastSeed = matchSeed;
                LastReason = reasonCode;
                receipt = new MatchRespawnReceipt(
                    matchSeed, reasonCode, Accepts ? Repositioned : 0, 0, Accepts);
                return Accepts;
            }
        }

        RecordingRespawn _seam;

        [SetUp]
        public void SetUp()
        {
            TeamRoster.Reset();
            LocalPlayerContext.Reset();
            MatchAuthority.Reset();
            AuthoritativeMatchRespawn.Reset();
            SpawnAllocator.Reset(0UL);

            // Domain reload is disabled and the scene-vehicle snapshot is a static: a
            // neighbouring fixture's staged vehicles would otherwise still be in it, and
            // Run would try to re-instantiate them into this test's bare scene. Re-capturing
            // against an empty scene empties it.
            MatchWorldReset.CaptureSceneVehicles();

            _seam = new RecordingRespawn();
        }

        [TearDown]
        public void TearDown()
        {
            AuthoritativeMatchRespawn.Reset();
            MatchAuthority.Reset();
            LocalPlayerContext.Reset();
            TeamRoster.Reset();
            SpawnAllocator.Reset(0UL);
        }

        // ------------------------------------------------------------------ the holder

        /// <summary>
        /// The control for every refusal test below. A holder that answered "performed, moved
        /// nobody" when nothing was installed would make "the authority repositioned zero
        /// players" and "there is no authority" the same observation.
        /// </summary>
        [Test]
        public void TheDefaultSeamRefusesRatherThanReportingAnEmptySuccess()
        {
            Assert.That(AuthoritativeMatchRespawn.IsInstalled, Is.False);

            bool performed = AuthoritativeMatchRespawn.TryRespawnAll(
                7UL, AuthoritativeMatchRespawn.MatchStartReason, out MatchRespawnReceipt receipt);

            Assert.That(performed, Is.False);
            Assert.That(receipt.Performed, Is.False);
            Assert.That(receipt.Repositioned, Is.Zero);
            Assert.That(receipt.MatchSeed, Is.EqualTo(7UL), "The receipt names what was asked.");
        }

        [Test]
        public void InstallingAndReleasingTheSeamIsSymmetric()
        {
            AuthoritativeMatchRespawn.Set(_seam);
            Assert.That(AuthoritativeMatchRespawn.IsInstalled, Is.True);
            Assert.That(AuthoritativeMatchRespawn.Current, Is.SameAs(_seam));

            AuthoritativeMatchRespawn.Clear(_seam);
            Assert.That(AuthoritativeMatchRespawn.IsInstalled, Is.False);
        }

        /// <summary>
        /// Teardown order between two session objects must not be able to blank a live seam —
        /// the same reason <c>SessionControl.Clear</c> takes an argument instead of being a
        /// bare reset.
        /// </summary>
        [Test]
        public void AStaleReleaseCannotBlankALiveSeam()
        {
            var stale = new RecordingRespawn();
            AuthoritativeMatchRespawn.Set(_seam);

            AuthoritativeMatchRespawn.Clear(stale);

            Assert.That(AuthoritativeMatchRespawn.Current, Is.SameAs(_seam));
        }

        [Test]
        public void SettingNullRestoresTheRefusingDefaultRatherThanLeavingAHole()
        {
            AuthoritativeMatchRespawn.Set(_seam);

            AuthoritativeMatchRespawn.Set(null);

            Assert.That(AuthoritativeMatchRespawn.Current, Is.Not.Null,
                "A null holder would make every call site carry a null check.");
            Assert.That(AuthoritativeMatchRespawn.IsInstalled, Is.False);
        }

        // ------------------------------------------------------------------ the world reset

        /// <summary>
        /// THE CLAIM. In a session the reset does not move bodies itself — it asks the
        /// authority, and the authority's answer reaches the report.
        /// </summary>
        [Test]
        public void ANetworkedWorldResetAsksTheAuthorityAndReportsWhatItMoved()
        {
            MatchAuthority.Set(new ServerAuthority());
            AuthoritativeMatchRespawn.Set(_seam);
            _seam.Repositioned = 16;

            MatchWorldReset.Report report = MatchWorldReset.Run(4242UL);

            Assert.That(_seam.Calls, Is.EqualTo(1));
            Assert.That(report.ParticipantsRepositioned, Is.EqualTo(16));
            Assert.That(report.PlayerRespawned, Is.True,
                "Sixteen bodies moved is a respawn, whoever performed it.");
        }

        /// <summary>
        /// The request carries the epoch the reset has JUST seeded, not the previous match's —
        /// otherwise match two's placements would be drawn from match one's stream and a
        /// restart would not be replayable from its own seed (§C7).
        /// </summary>
        [Test]
        public void TheRequestCarriesTheNewSpawnEpochAndANamedReason()
        {
            MatchAuthority.Set(new ServerAuthority());
            AuthoritativeMatchRespawn.Set(_seam);

            MatchWorldReset.Run(0xC0FFEEUL);

            Assert.That(_seam.LastSeed, Is.EqualTo(0xC0FFEEUL));
            Assert.That(_seam.LastReason,
                Is.EqualTo(AuthoritativeMatchRespawn.MatchStartReason),
                "An unlabelled mass reposition has nothing to say for itself in a trace.");
        }

        /// <summary>
        /// The offline path is untouched AND cannot double-fire. Offline the local spawn
        /// handler owns the single avatar; asking the seam as well would move a player twice.
        /// </summary>
        [Test]
        public void AnOfflineWorldResetNeverAsksTheSeam()
        {
            MatchAuthority.Reset(); // offline default
            AuthoritativeMatchRespawn.Set(_seam);

            MatchWorldReset.Run(1UL);

            Assert.That(_seam.Calls, Is.Zero,
                "Offline, RespawnManager owns the avatar. Two owners is one teleport too many.");
        }

        /// <summary>
        /// THE REGRESSION GUARD WITH TEETH. A session whose seam is missing must reposition
        /// NOBODY — it must not fall through to the offline local-avatar path, which on a
        /// dedicated server instantiates an unowned player rig, binds
        /// <c>LocalPlayerContext</c>, and by doing so tells the unattended loop that a human
        /// is watching. That is how match three stops being scheduled.
        /// </summary>
        [Test]
        public void ANetworkedResetWithNoSeamInstalledRepositionsNobody()
        {
            MatchAuthority.Set(new ServerAuthority());
            Assert.That(AuthoritativeMatchRespawn.IsInstalled, Is.False);

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(report.ParticipantsRepositioned, Is.Zero);
            Assert.That(report.PlayerRespawned, Is.False);
            Assert.That(LocalPlayerContext.Avatar, Is.Null,
                "A refused request must not conjure a local avatar on a server.");
        }

        [Test]
        public void ARefusedRequestIsNotReportedAsARespawn()
        {
            MatchAuthority.Set(new ServerAuthority());
            AuthoritativeMatchRespawn.Set(_seam);
            _seam.Accepts = false;

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(_seam.Calls, Is.EqualTo(1), "It was asked…");
            Assert.That(report.PlayerRespawned, Is.False, "…and refused, which is not a respawn.");
            Assert.That(report.ParticipantsRepositioned, Is.Zero);
        }

        // ------------------------------------------------------------------ the implementation

        /// <summary>
        /// §C11 on the performing side, and the only arm of <see cref="NetworkMatchRespawn"/>
        /// reachable without a live NGO session — which is the point: the refusal is checked
        /// BEFORE the client list is touched, so a peer that is not the server never reads a
        /// list NGO would throw for. A remote client asking for a mass respawn gets nothing.
        ///
        /// <para>The blank-reason arm sits behind the same gate and cannot be isolated here
        /// without a NetworkManager; it is a live-session claim, not an EditMode one.</para>
        /// </summary>
        [Test]
        public void TheNetworkImplementationRefusesWithoutAServerSession()
        {
            var implementation = new NetworkMatchRespawn(null);

            bool performed = implementation.TryRespawnAll(
                9UL, AuthoritativeMatchRespawn.MatchStartReason, out MatchRespawnReceipt receipt);

            Assert.That(performed, Is.False);
            Assert.That(receipt.Performed, Is.False);
            Assert.That(receipt.Repositioned, Is.Zero);
        }

        /// <summary>
        /// End to end through the holder, with the real implementation installed and no
        /// session behind it: a remote client's world reset asks and is refused, and nothing
        /// moves. The two halves of §C11 — Runtime may not act, the non-authority may not
        /// perform — meeting in one path.
        /// </summary>
        [Test]
        public void ARemoteClientRepositionsNobodyThroughTheRealImplementation()
        {
            MatchAuthority.Set(new RemoteClientAuthority());
            AuthoritativeMatchRespawn.Set(new NetworkMatchRespawn(null));

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(report.ParticipantsRepositioned, Is.Zero);
            Assert.That(report.PlayerRespawned, Is.False);
        }

        // ------------------------------------------------------------------ the match loop
        //
        // The orchestration claim: the seam is wired into the EXACT sequence the unattended
        // loop already runs — world reset, fresh spawn epoch, everyone respawned — rather than
        // sitting beside it waiting for a caller.

        /// <summary>
        /// Runs Unity's lifecycle callbacks by hand.
        ///
        /// <para><b>EditMode does not call them.</b> MonoBehaviour messages only fire in play
        /// mode unless the type carries <c>[ExecuteAlways]</c>, and <c>MatchDirector</c> does
        /// not: its <c>MatchCore</c> is built in <c>Awake</c>, so a component straight out of
        /// <c>AddComponent</c> throws from every member. Called in pairs, up and down, because
        /// <c>OnEnable</c> takes GameEvents subscriptions and domain reload is disabled — a
        /// fixture that skips the teardown half leaks a dead subscriber into the next test.
        /// The same helper, for the same reason, as <c>MatchLifecycleTests</c>; duplicated
        /// rather than shared because this suite has no base class and does not want one
        /// (Assets/Tests/CLAUDE.md).</para>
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

        GameObject _host;
        MatchDirector _director;
        string _profilePath;
        string _settingsPath;

        void BuildDirector()
        {
            // Never the real profile or the developer's settings: a match end is on the path
            // under test and StartMatch reads the rules. Same fixture shape as
            // MatchLifecycleTests and ProgressionTests.
            _profilePath = Path.Combine(Path.GetTempPath(),
                "tarsiege_respawn_seam_" + System.Guid.NewGuid().ToString("N") + ".json");
            ProfileStore.OverridePath = _profilePath;
            ProfileStore.ResetCache();

            _settingsPath = Path.Combine(Path.GetTempPath(),
                "tarsiege_respawn_seam_settings_" + System.Guid.NewGuid().ToString("N") + ".json");
            SettingsStore.OverridePath = _settingsPath;
            SettingsStore.ResetCache();

            _host = new GameObject("MatchRespawnSeamHost");
            _director = _host.AddComponent<MatchDirector>();
            _director.autoStart = true;
            _director.intermissionSeconds = 1f;
            Lifecycle(_director, "Awake", "OnEnable");
        }

        void TearDownDirector()
        {
            Lifecycle(_director, "OnDisable", "OnDestroy");
            if (_host != null) Object.DestroyImmediate(_host);
            _host = null;
            _director = null;

            ProfileStore.OverridePath = null;
            ProfileStore.ResetCache();
            if (_profilePath != null && File.Exists(_profilePath)) File.Delete(_profilePath);

            SettingsStore.OverridePath = null;
            SettingsStore.ResetCache();
            if (_settingsPath != null && File.Exists(_settingsPath)) File.Delete(_settingsPath);
        }

        /// <summary>Runs the authority forward in fixed steps, as Update would.</summary>
        void Advance(float seconds, float dt = 0.5f)
        {
            for (float t = 0f; t < seconds; t += dt) _director.TickAuthority(dt);
        }

        static ulong Bot(uint index) => TeamRoster.BotParticipantId + index;

        /// <summary>
        /// THE MISSION, as one assertion: match two of an unattended server repositions the
        /// roster, through the authority, against match two's own spawn epoch.
        /// </summary>
        [Test]
        public void MatchTwoRepositionsTheRosterThroughTheAuthority()
        {
            MatchAuthority.Set(new ServerAuthority());
            AuthoritativeMatchRespawn.Set(_seam);
            BuildDirector();
            try
            {
                TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
                TeamRoster.AdmitAs(Bot(1), ParticipantKind.Bot, Team.Beta);
                Assert.That(_director.MatchRunning, Is.True, "Match one is under way.");
                Assert.That(_seam.Calls, Is.Zero,
                    "The first match of a session has nobody to put back — the world has not "
                    + "been played in yet, and the avatars were only just placed.");

                ulong firstSeed = _director.MatchSeed;
                _director.EndMatch();
                Advance(2f);

                Assert.That(_director.MatchRunning, Is.True, "Match two started.");
                Assert.That(_director.MatchSeed, Is.Not.EqualTo(firstSeed));
                Assert.That(_seam.Calls, Is.EqualTo(1),
                    "…and it asked the authority to put everybody back. Before this seam it "
                    + "did not, and match two began with the roster scattered.");
                Assert.That(_seam.LastSeed, Is.EqualTo(_director.MatchSeed),
                    "Placement draws from match two's epoch, not match one's.");
            }
            finally
            {
                TearDownDirector();
            }
        }

        /// <summary>
        /// A remote client's frames must not reposition anybody — it never reaches the reset
        /// at all, because it may not start a match. The seam's own refusal is the second
        /// line of defence, not the first.
        /// </summary>
        [Test]
        public void ARemoteClientNeverAsksForAMassRespawn()
        {
            MatchAuthority.Set(new RemoteClientAuthority());
            AuthoritativeMatchRespawn.Set(_seam);
            BuildDirector();
            try
            {
                TeamRoster.AdmitAs(Bot(0), ParticipantKind.Bot, Team.Alpha);
                Advance(60f);

                Assert.That(_director.MatchRunning, Is.False);
                Assert.That(_seam.Calls, Is.Zero);
            }
            finally
            {
                TearDownDirector();
            }
        }
    }
}
