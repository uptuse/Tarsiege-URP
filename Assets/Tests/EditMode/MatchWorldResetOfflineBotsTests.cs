using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// THE OFFLINE HALF OF MATCH-START RESPAWN — the bots.
    ///
    /// <para><b>The gap this covers.</b> <c>MatchWorldReset</c> grew a networked arm
    /// (<c>IAuthoritativeMatchRespawn</c>) that puts every roster participant back on a spawn
    /// point for match two. The OFFLINE arm called <c>RespawnManager.RespawnLocalPlayer</c> and
    /// stopped, and that handler owns exactly one avatar: the human's. Bots belong to
    /// <c>OfflineBotDirector</c>, which is never told a new match started — it only has a
    /// per-bot DEATH timer. So a bot that died before the horn came back correctly, and a bot
    /// still STANDING when the horn blew kept standing, mid-field, wherever match one left it.
    /// Match two of an offline game began with the defence already in the enemy base, which is
    /// the same defect the networked seam was built to fix, one assembly lower down.</para>
    ///
    /// <para><b>What is deliberately NOT claimed here.</b> That a real <c>OfflineBotDirector</c>
    /// roster is repositioned — the director needs the Player prefab out of Resources, a
    /// terrain, flag stands and a running Update loop, which is PlayMode's job. What is proved
    /// is the whole of the rule: WHICH avatars move, which are left alone and why, that they
    /// draw from the epoch the reset just seeded, and that the count reports it.</para>
    /// </summary>
    public class MatchWorldResetOfflineBotsTests
    {
        readonly List<GameObject> _created = new List<GameObject>();
        readonly List<Component> _enabled = new List<Component>();

        [SetUp]
        public void SetUp()
        {
            RegistryOf<Health>.Items.Clear();
            RegistryOf<PlayerAvatar>.Items.Clear();
            RegistryOf<SpawnPoint>.Items.Clear();

            MatchAuthority.Reset();               // offline is the default composition
            AuthoritativeMatchRespawn.Reset();
            LocalPlayerContext.Reset();
            TeamRoster.Reset();

            // Destroy is play-mode only; the seam exists partly for this.
            MatchWorldReset.Despawn = go => Object.DestroyImmediate(go);

            SpawnAllocator.Probe = new AlwaysClearProbe();
            SpawnAllocator.Reset(0UL);

            // The scene-vehicle snapshot is a static that only a RuntimeInitializeOnLoadMethod
            // clears, and that never fires in EditMode: a neighbouring fixture's staged
            // vehicles would otherwise be re-instantiated into this test's bare scene.
            MatchWorldReset.CaptureSceneVehicles();
        }

        [TearDown]
        public void TearDown()
        {
            // Down before the objects die, and in mirror order: OnDisable does not run in
            // EditMode either, so a component this fixture hand-enabled has to be
            // hand-disabled or it stays in RegistryOf<T> after its GameObject is gone.
            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            MatchWorldReset.Despawn = null;
            GameEvents.NotificationsMuted = false;

            for (int i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            _created.Clear();

            RegistryOf<Health>.Items.Clear();
            RegistryOf<PlayerAvatar>.Items.Clear();
            RegistryOf<SpawnPoint>.Items.Clear();

            SpawnAllocator.Probe = null;
            SpawnAllocator.Reset(0UL);
            LocalPlayerContext.Reset();
            TeamRoster.Reset();
            MatchAuthority.Reset();
            AuthoritativeMatchRespawn.Reset();
            MatchWorldReset.CaptureSceneVehicles(); // leave no snapshot of ours behind
        }

        // --------------------------------------------------------- the EditMode lifecycle seam

        /// <summary>
        /// <b>EDIT MODE DOES NOT RUN <c>Awake</c> OR <c>OnEnable</c>.</b> Neither
        /// <see cref="Health"/> nor <see cref="PlayerAvatar"/> nor <see cref="SpawnPoint"/> is
        /// <c>[ExecuteAlways]</c>, so <c>AddComponent</c> here yields a component that never
        /// registered itself — and the code under test walks
        /// <c>RegistryOf&lt;PlayerAvatar&gt;.Items</c>, so every avatar staged without this
        /// would be invisible and every assertion would pass vacuously against an empty world.
        /// That exact vacuity is what <c>MatchWorldResetTests</c> was once blessed red for.
        ///
        /// <para>Duplicated from that fixture rather than shared: Assets/Tests/CLAUDE.md
        /// forbids inventing a base class, and a helper this small is cheaper copied than
        /// coupled.</para>
        /// </summary>
        void EnableInEditMode(Component component)
        {
            Invoke(component, "Awake");
            Invoke(component, "OnEnable");
            _enabled.Add(component);
        }

        static void Invoke(Component component, string method)
        {
            MethodInfo info = component.GetType().GetMethod(
                method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null && info.GetParameters().Length == 0)
                info.Invoke(component, null);
        }

        /// <summary>
        /// The PhysX-backed default answers <c>Physics.CheckCapsule</c> against a scene with no
        /// colliders in it, which is honest but leaves the allocator's degradation ladder
        /// untested from here. This makes every marker usable so the assertions below are about
        /// WHO was placed, not about how crowded a bare test scene is.
        /// </summary>
        sealed class AlwaysClearProbe : ISpawnClearanceProbe
        {
            public bool IsBodyClear(Vector3 standPosition) => true;
            public float NearestHostileDistance(Vector3 standPosition, Team team) =>
                float.PositiveInfinity;
        }

        SpawnPoint Marker(Team team, int ordinal, Vector3 position)
        {
            var go = new GameObject($"SpawnPoint_{team}_{ordinal}");
            go.transform.position = position;
            _created.Add(go);

            SpawnPoint marker = go.AddComponent<SpawnPoint>();
            marker.team = team;
            marker.ordinal = ordinal;
            // Team and ordinal FIRST: OnEnable files the marker and the allocator sorts by
            // ordinal, so a marker enabled before it is configured sorts as team Neutral.
            EnableInEditMode(marker);
            return marker;
        }

        /// <summary>
        /// A bot rig reduced to what the reposition rule actually reads: the registry entry,
        /// the AI marker, a team and a Health it can ask "are you alive". No PlayerMotor —
        /// <c>PlayerMotor.Teleport</c> needs a CharacterController and a bound GroundProbe, and
        /// the production path null-guards the motor precisely so a fixture like this one
        /// exercises the REAL method rather than a stub of it.
        /// </summary>
        PlayerAvatar Bot(string name, Team team, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.position = at;
            _created.Add(go);

            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.category = HealthCategory.Player;
            health.destroyOnDeath = false;   // Destroy is illegal in EditMode
            health.team = team;
            EnableInEditMode(health);

            go.AddComponent<AiControlled>();

            var avatar = go.AddComponent<PlayerAvatar>();
            avatar.team = team;
            EnableInEditMode(avatar);        // Awake caches `health`, OnEnable registers
            Assert.That(avatar.health, Is.SameAs(health),
                "PlayerAvatar.Awake did not cache its Health sibling; the liveness filter " +
                "under test reads that field and would silently treat corpses as living");
            return avatar;
        }

        /// <summary>A human rig: the same thing WITHOUT the AI marker.</summary>
        PlayerAvatar Human(Team team, Vector3 at)
        {
            var go = new GameObject("Human");
            go.transform.position = at;
            _created.Add(go);

            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.category = HealthCategory.Player;
            health.destroyOnDeath = false;
            health.team = team;
            EnableInEditMode(health);

            var avatar = go.AddComponent<PlayerAvatar>();
            avatar.team = team;
            EnableInEditMode(avatar);
            LocalPlayerContext.Set(avatar);
            return avatar;
        }

        static void Kill(Health health) => health.ApplyDamage(new DamageInfo
        {
            amount = health.maxHealth * 10f,
            type = DamageType.Explosive,
            sourceTeam = Team.Beta
        });

        // ------------------------------------------------------------------ the claim

        /// <summary>
        /// THE MISSION, as one assertion: a living bot standing in the enemy base when the horn
        /// blows is on an Alpha spawn marker when match two starts.
        /// </summary>
        [Test]
        public void ALivingBotIsPutBackOnItsOwnTeamsSpawnPoint()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            var midfield = new Vector3(500f, 0f, 500f);
            PlayerAvatar bot = Bot("Bot_Alpha", Team.Alpha, midfield);

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(bot.transform.position, Is.Not.EqualTo(midfield),
                "the bot is still standing where match one left it — which is the defect: "
                + "OfflineBotDirector only has a per-bot DEATH timer and is never told a new "
                + "match started.");
            Assert.That(bot.transform.position.x, Is.EqualTo(10f).Within(0.001f));
            Assert.That(bot.transform.position.z, Is.EqualTo(10f).Within(0.001f));
            Assert.That(report.ParticipantsRepositioned, Is.EqualTo(1),
                "the count is the diagnostic: a reset that moved nobody must not look "
                + "identical to one that moved the whole roster.");
        }

        /// <summary>
        /// Both teams, several bots, one marker each — so the placement is unambiguous and the
        /// rule "your OWN team's marker" is what is being read rather than "any marker".
        /// </summary>
        [Test]
        public void EveryLivingBotMovesAndTeamsAreNotSwapped()
        {
            Marker(Team.Alpha, 100, new Vector3(-40f, 0f, 0f));
            Marker(Team.Beta, 200, new Vector3(40f, 0f, 0f));

            PlayerAvatar alpha1 = Bot("Bot_A1", Team.Alpha, Vector3.zero);
            PlayerAvatar alpha2 = Bot("Bot_A2", Team.Alpha, Vector3.zero);
            PlayerAvatar beta = Bot("Bot_B1", Team.Beta, Vector3.zero);

            MatchWorldReset.Report report = MatchWorldReset.Run(7UL);

            Assert.That(alpha1.transform.position.x, Is.EqualTo(-40f).Within(0.001f));
            Assert.That(alpha2.transform.position.x, Is.EqualTo(-40f).Within(0.001f));
            Assert.That(beta.transform.position.x, Is.EqualTo(40f).Within(0.001f));
            Assert.That(report.ParticipantsRepositioned, Is.EqualTo(3));
        }

        // ------------------------------------------------------------------ who is left alone

        /// <summary>
        /// A dead bot is mid-timer inside the director, with its motor and CharacterController
        /// switched off to freeze the corpse for the kill to read. Moving that corpse would put
        /// a frozen body on a spawn point and let the director move it AGAIN seconds later.
        /// </summary>
        [Test]
        public void ADeadBotIsLeftToItsOwnRespawnTimer()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            var wherefell = new Vector3(300f, 0f, 300f);
            PlayerAvatar bot = Bot("Bot_Dead", Team.Alpha, wherefell);
            Kill(bot.health);
            Assert.That(bot.health.IsAlive, Is.False, "the fixture did not actually kill it");

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(bot.transform.position, Is.EqualTo(wherefell));
            Assert.That(report.ParticipantsRepositioned, Is.Zero,
                "a corpse the director is about to respawn is not a participant this reset "
                + "put back.");
        }

        /// <summary>
        /// The human is <c>RespawnManager</c>'s, and that handler DESTROYS the avatar and spawns
        /// a fresh one. Moving the old body here as well would teleport a rig that is about to
        /// be thrown away, and — the part that would actually hurt — would consume a spawn
        /// marker reservation the fresh avatar then has to route around.
        /// </summary>
        [Test]
        public void TheHumanIsNotTouchedByTheBotPass()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            var standing = new Vector3(200f, 0f, 200f);
            PlayerAvatar human = Human(Team.Alpha, standing);

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(human.transform.position, Is.EqualTo(standing));
            Assert.That(report.ParticipantsRepositioned, Is.Zero,
                "no spawn handler is installed in this fixture, so nobody moved at all — and "
                + "the bot pass must not have counted the human as a bot.");
            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.Zero,
                "an untouched human must not have consumed an ordinal either; the epoch is "
                + "replayable only if exactly the placements that happened advanced it.");
        }

        /// <summary>
        /// An avatar with no <see cref="AiControlled"/> marker is a person, whoever is looking
        /// at it. This is the same claim as the test above without relying on
        /// <c>LocalPlayerContext</c> — the marker is the primary filter and the context check is
        /// belt and braces, so each has to hold on its own.
        /// </summary>
        [Test]
        public void AnUnmarkedAvatarIsNeverMovedEvenWithNoLocalPlayerSet()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            PlayerAvatar human = Human(Team.Alpha, new Vector3(200f, 0f, 200f));
            LocalPlayerContext.Reset(); // nobody is "the local player" any more

            MatchWorldReset.Run(1UL);

            Assert.That(human.transform.position.x, Is.EqualTo(200f).Within(0.001f),
                "the AI marker, not the local-player context, is what says 'this is not a "
                + "person'. A rig with no marker is never moved by this pass.");
        }

        // ------------------------------------------------------------------ the spawn epoch

        /// <summary>
        /// THE ORDERING CLAIM. <c>Run</c> reseeds the allocator and THEN places bodies, so a
        /// restarted match's placements are drawn from the seed that names it (§C7). A pass
        /// that ran before <c>SpawnAllocator.Reset</c> would draw from match one's stream and
        /// leave the restart unreplayable — and would report a non-zero ordinal count from the
        /// PREVIOUS epoch, which is what this measures.
        /// </summary>
        [Test]
        public void BotsDrawFromTheEpochTheResetJustSeeded()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            Bot("Bot_A1", Team.Alpha, Vector3.zero);
            Bot("Bot_A2", Team.Alpha, Vector3.zero);

            // Burn some ordinals in the OLD epoch, as a played match would.
            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);
            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);
            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.EqualTo(2));

            MatchWorldReset.Run(0xC0FFEEUL);

            Assert.That(SpawnAllocator.MatchSeed, Is.EqualTo(0xC0FFEEUL));
            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.EqualTo(2),
                "two bots were placed, and they are the FIRST two requests of the new epoch — "
                + "the pre-reset pair did not carry over.");
        }

        /// <summary>
        /// A second horn must be safe. The bodies are already on their markers, so this is the
        /// property that a restart during a restart, or a doubled call, cannot corrupt.
        /// </summary>
        [Test]
        public void RunningTheResetTwiceIsSafe()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            PlayerAvatar bot = Bot("Bot_A1", Team.Alpha, new Vector3(500f, 0f, 500f));

            MatchWorldReset.Run(1UL);
            MatchWorldReset.Report second = MatchWorldReset.Run(1UL);

            Assert.That(second.ParticipantsRepositioned, Is.EqualTo(1));
            Assert.That(bot.transform.position.x, Is.EqualTo(10f).Within(0.001f));
        }

        // ------------------------------------------------------------------ the networked arm

        /// <summary>
        /// THE REGRESSION GUARD WITH TEETH. §C11 forbids presentation from teleporting a
        /// networked body, and <c>NetworkMatchRespawn</c> already handles every networked
        /// participant INCLUDING server-driven bots. A bot pass that also ran in a session
        /// would move the same body twice — once through the authority and once behind its
        /// back — which is a client-side teleport by another name.
        /// </summary>
        [Test]
        public void TheBotPassNeverRunsInASession()
        {
            Marker(Team.Alpha, 100, new Vector3(10f, 0f, 10f));
            var midfield = new Vector3(500f, 0f, 500f);
            PlayerAvatar bot = Bot("Bot_Alpha", Team.Alpha, midfield);
            MatchAuthority.Set(new ServerAuthority());

            MatchWorldReset.Report report = MatchWorldReset.Run(1UL);

            Assert.That(bot.transform.position, Is.EqualTo(midfield),
                "Runtime moved a body in a session. The authority owns that act — "
                + "IAuthoritativeMatchRespawn — and doing it here as well is exactly the "
                + "double reposition §C11 forbids.");
            Assert.That(report.ParticipantsRepositioned, Is.Zero,
                "no seam is installed, so the session arm refuses and reports nobody.");
        }

        /// <summary>A live session this process is the server for.</summary>
        sealed class ServerAuthority : IMatchAuthority
        {
            public bool IsAuthority => true;
            public bool IsNetworked => true;
        }
    }
}
