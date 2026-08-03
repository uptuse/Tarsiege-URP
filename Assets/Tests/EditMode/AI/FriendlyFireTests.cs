using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests.EditMode
{
    /// <summary>
    /// Locks the AI friendly-fire contract that playtest findings F0020/F0021 paid
    /// for: an AI shooter (base or deployed turret, autonomous flyer, bot avatar,
    /// bot-driven vehicle) can never damage its own team, while player-sourced
    /// friendly fire — a deliberate design pillar, and the thing disc jumps are
    /// built on — stays fully live.
    ///
    /// These assert on <see cref="FriendlyFire"/> and <see cref="TargetFilter"/>
    /// directly rather than on damage delivered through a scene, because EditMode
    /// runs no Awake/OnEnable: the registries the hold-fire heuristics walk are
    /// empty here. That split is deliberate — the damage gate is the backstop and
    /// is what must hold unconditionally.
    /// </summary>
    public class FriendlyFireTests
    {
        GameObject _shooter;
        GameObject _victim;

        [TearDown]
        public void TearDown()
        {
            if (_shooter != null) Object.DestroyImmediate(_shooter);
            if (_victim != null) Object.DestroyImmediate(_victim);
            _shooter = null;
            _victim = null;
        }

        static Health MakeVictim(string name, Team team, out GameObject go)
        {
            go = new GameObject(name);
            var health = go.AddComponent<Health>();
            health.team = team;
            return health;
        }

        GameObject MakeShooter<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.AddComponent<T>();
            return go;
        }

        // --- turret sources -------------------------------------------------

        [Test]
        public void TurretShot_AtOwnTeam_IsBlocked()
        {
            _shooter = MakeShooter<BaseTurret>("AlphaTurret");
            Health victim = MakeVictim("AlphaBot", Team.Alpha, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.True,
                "F0021: an Alpha turret must not damage an Alpha bot.");
        }

        [Test]
        public void TurretShot_AtEnemy_IsNotBlocked()
        {
            _shooter = MakeShooter<BaseTurret>("AlphaTurret");
            Health victim = MakeVictim("BetaBot", Team.Beta, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.False,
                "turrets must still kill the enemy.");
        }

        [Test]
        public void TurretSplash_OnItself_IsBlocked()
        {
            // F0020: 'Beta Mortar Turret destroyed by Beta Mortar Turret'. The turret
            // is on its own team, so the same gate covers the suicide case; it does
            // not depend on MinSafeRange predicting the impact correctly.
            _shooter = MakeShooter<BaseTurret>("BetaMortarTurret");
            var health = _shooter.AddComponent<Health>();
            health.team = Team.Beta;

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Beta, health), Is.True);
        }

        [Test]
        public void TurretShot_AtNeutral_IsNotBlocked()
        {
            _shooter = MakeShooter<BaseTurret>("AlphaTurret");
            Health victim = MakeVictim("NeutralProp", Team.Neutral, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.False,
                "Neutral is owned by nobody, so it is never team-gated.");
        }

        // --- bot sources ----------------------------------------------------

        [Test]
        public void BotShot_AtOwnTeam_IsBlocked()
        {
            // The addendum's 'Rover killed teammate + itself' persisted after the
            // dummies were gone, so the bot path needs the same backstop turrets get.
            _shooter = MakeShooter<AiControlled>("AlphaBot");
            Health victim = MakeVictim("AlphaTeammate", Team.Alpha, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.True);
        }

        [Test]
        public void AutonomousFlyerShot_AtOwnTeam_IsBlocked()
        {
            // Patrol Shrikes fly the same loop, so a wingmate sits dead-centre in
            // the fire cone; they shot each other down.
            _shooter = MakeShooter<FlyerAI>("PatrolShrike");
            Health victim = MakeVictim("WingmateShrike", Team.Alpha, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.True);
        }

        [Test]
        public void BotDrivenVehicle_ReportingVehicleAsOwner_IsBlocked()
        {
            // VehicleSeat attributes the shot to the vehicle root, and a seated
            // avatar is disabled underneath it, so the scan has to reach inactive
            // children or a bot gunner reads as a human.
            _shooter = new GameObject("BotHavoc");
            var seated = new GameObject("SeatedBot");
            seated.transform.SetParent(_shooter.transform);
            seated.AddComponent<AiControlled>();
            seated.SetActive(false);

            Health victim = MakeVictim("AlphaTeammate", Team.Alpha, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.True);
        }

        // --- the pillar this must not break ---------------------------------

        [Test]
        public void PlayerShot_AtOwnTeam_IsNotBlocked()
        {
            _shooter = new GameObject("HumanPlayer");
            Health victim = MakeVictim("AlphaTeammate", Team.Alpha, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, victim), Is.False,
                "player friendly fire is deliberate and must survive this gate.");
        }

        [Test]
        public void PlayerSelfDamage_IsNotBlocked()
        {
            // The disc jump is fire-at-feet + jump + jet; gating self-splash here
            // would silently delete it.
            _shooter = new GameObject("HumanPlayer");
            var health = _shooter.AddComponent<Health>();
            health.team = Team.Alpha;

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Alpha, health), Is.False);
        }

        [Test]
        public void NullSourceOrVictim_IsNotBlocked()
        {
            Health victim = MakeVictim("AlphaBot", Team.Alpha, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(null, Team.Alpha, victim), Is.False);
            Assert.That(FriendlyFire.BlocksDamage(_victim, Team.Alpha, null), Is.False);
        }

        [Test]
        public void NeutralSourceTeam_IsNotBlocked()
        {
            _shooter = MakeShooter<BaseTurret>("UnownedTurret");
            Health victim = MakeVictim("NeutralProp", Team.Neutral, out _victim);

            Assert.That(FriendlyFire.BlocksDamage(_shooter, Team.Neutral, victim), Is.False);
        }

        // --- acquisition side (locks the already-landed item 1) --------------

        [Test]
        public void TargetFilter_RejectsOwnTeamAndNeutral_AcceptsHostile()
        {
            // Well clear of the ground planes other EditMode fixtures leave behind,
            // so the LOS raycast is testing the team rule and nothing else.
            var target = new GameObject("Candidate");
            target.transform.position = new Vector3(0f, 50f, 20f);
            var entity = target.AddComponent<TargetableEntity>();

            try
            {
                entity.team = Team.Alpha;
                Assert.That(TargetFilter.IsValidTarget(Team.Alpha, Vector3.zero, entity, 100f),
                    Is.False, "a turret must never acquire its own team.");

                entity.team = Team.Neutral;
                Assert.That(TargetFilter.IsValidTarget(Team.Alpha, Vector3.zero, entity, 100f),
                    Is.False, "Neutral is hostile to nobody.");

                entity.team = Team.Beta;
                Assert.That(TargetFilter.IsValidTarget(Team.Alpha, Vector3.zero, entity, 100f),
                    Is.True, "an un-cloaked hostile in range and LOS is engageable.");
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void TargetFilter_RejectsHostileBeyondRange()
        {
            var target = new GameObject("FarCandidate");
            target.transform.position = new Vector3(0f, 0f, 500f);
            var entity = target.AddComponent<TargetableEntity>();
            entity.team = Team.Beta;

            try
            {
                Assert.That(TargetFilter.IsValidTarget(Team.Alpha, Vector3.zero, entity, 100f),
                    Is.False);
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
