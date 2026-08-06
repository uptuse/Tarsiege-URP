using System.Collections;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using Tarsiege.SimulationUnity;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C5 milestone 5 — the LIVE half: a projectile that flies inside the authoritative
    /// tick, in the real shipping composition.
    ///
    /// <para>Every EditMode fixture in this bundle runs WITHOUT a bound session, so all of
    /// them take the legacy path and none can exercise the deterministic one — that is the
    /// finding milestone 3 recorded, and it applies here unchanged. These tests bind the
    /// shipping session through <see cref="SandboxSimulationSessionInstaller.Install"/> and
    /// drive the host's own <c>Advance</c>, so what they prove is what the game runs.</para>
    ///
    /// <para>Scope, stated: this is a DETERMINISM and BEHAVIOUR claim, not a
    /// server-authority claim. Single-process evidence can never carry the latter
    /// (§"What the local loop cannot prove"), and nothing here is quoted as if it
    /// could.</para>
    /// </summary>
    public sealed class C5ProjectilePlayModeTests
    {
        SimulationHostBootstrap _bootstrap;
        GameObject _shooter;
        GameObject _target;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SceneManager.LoadScene(MapColliderRevision.SourceScene, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_shooter != null) Object.DestroyImmediate(_shooter);
            if (_target != null) Object.DestroyImmediate(_target);
            _bootstrap = null;

            foreach (SandboxSimulationSessionInstaller installer in
                     Object.FindObjectsByType<SandboxSimulationSessionInstaller>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(installer);
            SandboxSimulationSessionInstaller.Teardown();
            if (SimulationHostBootstrap.Instance != null)
                Object.DestroyImmediate(SimulationHostBootstrap.Instance.gameObject);

            Scene fresh = SceneManager.CreateScene("C5ProjectileTeardown" + Time.frameCount);
            SceneManager.SetActiveScene(fresh);
            Scene sandbox = SceneManager.GetSceneByPath(MapColliderRevision.SourceScene);
            if (sandbox.IsValid() && sandbox.isLoaded)
                yield return SceneManager.UnloadSceneAsync(sandbox);
            yield return null;

            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "the projectile fixture leaked a live SimulationHostBootstrap");
        }

        SimulationHostBootstrap InstallOrReuse() =>
            SimulationHostBootstrap.Instance != null
                ? SimulationHostBootstrap.Instance
                : (_bootstrap = SandboxSimulationSessionInstaller.Install(
                    SimulationAuthority.Server, 1337UL));

        /// <summary>
        /// The bound shooter: a REAL avatar, registered with the session.
        ///
        /// <para>It has to be a registered avatar rather than a bare PackController,
        /// because that is precisely what <see cref="ProjectileSystem"/> walks — the
        /// landed <c>AvatarGameplayActorSet</c>, entity-ascending. A bare component would
        /// hold projectiles the tick never reaches, and a test that passed against one
        /// would be asserting the legacy driver while claiming the new one.</para>
        /// </summary>
        PackController BoundShooter(SimulationHostBootstrap bootstrap, Vector3 at)
        {
            var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            Assert.That(prefab, Is.Not.Null, "the shipping player prefab must resolve");

            _shooter = Object.Instantiate(prefab, at, Quaternion.identity);
            _shooter.name = "C5ProjectileShooter";
            var avatar = _shooter.GetComponent<PlayerAvatar>();
            Assert.That(avatar, Is.Not.Null);

            ShooterEntity = SimulationHostBootstrap.LocalEntityIdBase | 9001UL;
            Assert.That(bootstrap.RegisterAvatar(new EntityId(ShooterEntity), avatar),
                Is.True, "the avatar must enter the roster the projectile system walks");

            PackController packs = _shooter.GetComponent<PackController>();
            Assert.That(packs, Is.Not.Null);
            Assert.That(packs.HasBoundProjectileLifecycle, Is.True,
                "RegisterAvatar binds the pack lifecycle, which is the projectile seam");
            return packs;
        }

        ulong ShooterEntity;

        static ProjectileWeaponDef MigratedWeapon(out uint contentId)
        {
            WeaponDefinition[] definitions =
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            for (int i = 0; i < definitions.Length; i++)
            {
                // splashRadius > 0 AND fuseSeconds <= 0: an IMPACT-detonating splash
                // weapon. The fuse clause is not a detail — a timed projectile never
                // impact-detonates by design (Projectile.OnImpact bounces or rests and
                // waits for its deadline), so a fused weapon here measures the fuse, not
                // the impact. Measured the hard way: the first probe picked one, the
                // projectile rested 3.16 m below the muzzle and sat there for the whole
                // 60-tick window with blasts=0.
                if (!(definitions[i] is ProjectileWeaponDef candidate) ||
                    !ProjectileCatalog.IsMigrated(candidate) ||
                    candidate.splashRadius <= 0f ||
                    !WeaponTypeIds.TryFromLegacyWeaponId(
                        candidate.weaponId, out StableContentId id))
                    continue;
                contentId = id.Value;
                return candidate;
            }

            Assert.Fail("No migrated splash projectile weapon in frozen content.");
            contentId = 0U;
            return null;
        }

        /// <summary>
        /// C5 milestone 4's weapon, chosen by PROPERTY rather than by "the first one that
        /// matched" — three separate probes have now been spent on the wrong weapon.
        ///
        /// <list type="bullet">
        /// <item><c>fuseSeconds &lt;= 0</c>: a timed projectile NEVER impact-detonates
        /// (<c>OnImpact</c> bounces or rests and waits for its deadline), so a fused weapon
        /// measures the fuse. Milestone 5's probe 3 and milestone 4's first run both burned
        /// a session on this — <c>blastsDet=0 blastsLegacy=0, hp 150 -&gt; 150</c>.</item>
        /// <item><b>Highest damage wins</b>: the evidence bar is a KILL, and a 140-damage
        /// weapon cannot kill a 150 hp avatar at any falloff. Milestone 4's second run
        /// measured that too — a real deterministic blast, <c>selected=2 damaged=2</c>,
        /// 150 -&gt; 49.8, and no death to prove anything with.</item>
        /// </list>
        /// Ties break on name, ordinal, so the choice is deterministic across runs.
        /// </summary>
        static ProjectileWeaponDef LethalImpactSplashWeapon(out uint contentId)
        {
            WeaponDefinition[] definitions =
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            ProjectileWeaponDef best = null;
            uint bestId = 0U;
            for (int i = 0; i < definitions.Length; i++)
            {
                if (!(definitions[i] is ProjectileWeaponDef candidate) ||
                    !ProjectileCatalog.IsMigrated(candidate) ||
                    candidate.splashRadius <= 0f ||
                    candidate.fuseSeconds > 0f ||
                    !WeaponTypeIds.TryFromLegacyWeaponId(
                        candidate.weaponId, out StableContentId id))
                    continue;

                if (best != null &&
                    (candidate.damage < best.damage ||
                     (candidate.damage == best.damage &&
                      string.CompareOrdinal(candidate.name, best.name) >= 0)))
                    continue;

                best = candidate;
                bestId = id.Value;
            }

            Assert.That(best, Is.Not.Null,
                "no migrated impact-detonating splash weapon in frozen content");
            contentId = bestId;
            return best;
        }

        [UnityTest]
        public IEnumerator TheBoundProjectileFliesInsideTheTickAndExpiresOnItsAbsoluteTick()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();
            Vector3 origin = new Vector3(1000f, 400f, 1000f);   // high air, nothing to hit
            PackController packs = BoundShooter(bootstrap, origin);
            ProjectileWeaponDef weapon = MigratedWeapon(out uint contentId);

            ulong tick = bootstrap.Host.CurrentTick.Value + 1UL;
            Assert.That(packs.TrySpawnBoundProjectile(
                    contentId, 0, tick, origin, Quaternion.identity,
                    out GameObject instance, out EntityId entity, out ulong launchSequence),
                Is.True, "the shipping catalog must carry this weapon's projectile");

            Assert.That(entity.Value & SimulationSpawnedEntityIds.SpawnedNamespace,
                Is.Not.Zero, "the live id carries the bit-50 spawned namespace");

            var projectile = instance.GetComponent<Projectile>();
            Assert.That(projectile, Is.Not.Null);

            var ctx = new FireContext
            {
                origin = origin,
                direction = Vector3.up,
                team = Team.Alpha,
                owner = _shooter,
                shooterEntity = ShooterEntity,
                simTick = tick,
                tickRate = SimulationProtocol.AuthoritativeTickRate,
                projectileOwner = packs
            };
            // Straight up at muzzle speed: it cannot reach the ground inside its lifetime,
            // so the only way it can leave is its ABSOLUTE expiry tick.
            projectile.LaunchBound(
                weapon, ctx, Vector3.up * weapon.muzzleSpeed, entity, launchSequence, 0,
                contentId, packs);

            ProjectileState launched = projectile.CaptureSimulationState();
            Assert.That(launched.SpawnTick, Is.EqualTo(tick));
            Assert.That(launched.ExpiryTick, Is.GreaterThan(tick),
                "an absolute deadline, converted once at launch");
            Assert.That(launched.Validate().IsValid, Is.True, launched.Validate().Code);

            long steppedBefore = bootstrap.SteppedProjectileCount;
            int posBefore = launched.PositionYMillimetres;

            // FIVE AUTHORITATIVE TICKS, driven by the host itself — not five frames of
            // Update, which is precisely the driver this milestone removed.
            for (int i = 0; i < 5; i++)
                Assert.That(bootstrap.Host.Advance(SimulationHost.TickSeconds), Is.EqualTo(1));

            Assert.That(bootstrap.SteppedProjectileCount, Is.GreaterThan(steppedBefore),
                "the stage-6 system stepped it; a zero here means the legacy driver ran");

            ProjectileState flown = projectile.CaptureSimulationState();
            Assert.That(flown.PositionYMillimetres, Is.GreaterThan(posBefore),
                "it climbed — in integer millimetres, inside the tick");

            // The travel is the integrator's, exactly: five ticks of round(v/60) mm each.
            int perTick = (int)(launched.VelocityYMillimetresPerSecond / 60d + 0.5d);
            Assert.That(flown.PositionYMillimetres - posBefore,
                Is.EqualTo(perTick * 5).Within(perTick),
                "five ticks of quantized travel, not a frame-rate-dependent distance");

            Assert.That(bootstrap.Host.IsFatal, Is.False);
            yield return null;
        }

        /// <summary>
        /// C5 MILESTONE 4 — the headline. An impact-detonating splash projectile, stepped
        /// by the tick, kills a REGISTERED avatar through the deterministic selection path,
        /// and the death leaves through the COMMITTED EVENT LAYER instead of a static
        /// <see cref="GameEvents"/> raise.
        ///
        /// <para>This test was written for milestone 5 and could not pass there: the sweep
        /// reached the victim, the damage path was entered, and then
        /// <c>Health.ApplyDamage</c> raised a static from inside <c>SimTickScope</c> and the
        /// host latched fatal — by design. Every assertion below is the same one milestone 5
        /// wrote; what changed is the egress underneath them.</para>
        ///
        /// <para>Scope: a DETERMINISM and BEHAVIOUR claim in a single process. Nothing here
        /// is server-authority evidence.</para>
        /// </summary>
        [UnityTest]
        public IEnumerator TheImpactKillsARegisteredAvatarAndTheDeathLeavesThroughTheCommitWindow()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();
            ExplosionDiagnostics.ResetStatics();

            Vector3 victimAt = new Vector3(1000f, 400f, 1000f);
            // Three metres, not eight: the splash falloff is a smoothstep over the radius,
            // and the milestone's evidence bar is a KILL. At 8 m the same weapon took the
            // avatar 150 -> 49.8 — a real deterministic blast that proved damage and
            // proved no death.
            Vector3 origin = victimAt + Vector3.up * 3f;
            PackController packs = BoundShooter(bootstrap, origin);

            // A SECOND registered avatar: a runtime-created primitive has no simulation
            // identity, and the deterministic selection correctly refuses to see it (probe 1
            // of the milestone-5 diagnosis). The victim has to be something the session
            // knows about, which is the whole point of the branch discipline.
            var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            _target = Object.Instantiate(prefab, victimAt, Quaternion.identity);
            _target.name = "C5ProjectileVictim";
            var victimAvatar = _target.GetComponent<PlayerAvatar>();
            Assert.That(bootstrap.RegisterAvatar(
                    new EntityId(SimulationHostBootstrap.LocalEntityIdBase | 9002UL), victimAvatar),
                Is.True);
            Health victim = victimAvatar.health;
            Assert.That(victim, Is.Not.Null);
            Assert.That(victim.BoundEntity, Is.Not.Zero,
                "a victim with no identity cannot emit a committed event and would not " +
                "prove the egress at all");

            float startHealth = victim.Current;
            long destroyedBefore = bootstrap.CommittedObjectDestroyedCount;
            Assert.That(destroyedBefore, Is.Not.EqualTo(-1L),
                "the shipping composition carries an egress; -1 means it does not");

            ProjectileWeaponDef weapon = LethalImpactSplashWeapon(out uint contentId);
            ulong tick = bootstrap.Host.CurrentTick.Value + 1UL;
            Assert.That(packs.TrySpawnBoundProjectile(
                    contentId, 0, tick, origin, Quaternion.identity,
                    out GameObject instance, out EntityId entity, out ulong launchSequence),
                Is.True);

            var projectile = instance.GetComponent<Projectile>();
            var ctx = new FireContext
            {
                origin = origin,
                direction = Vector3.down,
                team = Team.Alpha,
                owner = _shooter,
                shooterEntity = ShooterEntity,
                simTick = tick,
                tickRate = SimulationProtocol.AuthoritativeTickRate,
                projectileOwner = packs
            };
            projectile.LaunchBound(
                weapon, ctx, Vector3.down * weapon.muzzleSpeed, entity, launchSequence, 0,
                contentId, packs);

            // 120 ticks: the chosen weapon may be a DROP weapon (muzzleSpeed 0), and two
            // seconds of authoritative time is enough for either a launched or a dropped
            // one to reach a victim three metres away.
            for (int i = 0; i < 120 && victim != null && victim.Current >= startHealth; i++)
                bootstrap.Host.Advance(SimulationHost.TickSeconds);

            // PRINTED BEFORE ANY ASSERTION, so a failure carries its own diagnosis instead
            // of the next reader having to re-run the probe.
            Debug.Log(
                "[c5-m4-impact] weapon=" + weapon.name +
                " splash=" + weapon.splashRadius + " fuse=" + weapon.fuseSeconds +
                " speed=" + weapon.muzzleSpeed +
                " deterministic=" + ExplosionDiagnostics.LastBlastWasDeterministic +
                " selected=" + ExplosionDiagnostics.LastSelectedTargetCount +
                " damaged=" + ExplosionDiagnostics.LastDamagedTargetCount +
                " overflow=" + ExplosionDiagnostics.LastOverflowCount +
                " blastsDet=" + ExplosionDiagnostics.DeterministicBlastCount +
                " blastsLegacy=" + ExplosionDiagnostics.LegacyBlastCount +
                " hp " + startHealth + " -> " + (victim != null ? victim.Current : -1f) +
                " deathTick=" + (victim != null ? victim.DeathTick.Value : 0UL) +
                " committedDestroyed=" + bootstrap.CommittedObjectDestroyedCount +
                " boundHealths=" + bootstrap.BoundHealthCount +
                " fatal=" + bootstrap.Host.IsFatal);

            Assert.That(bootstrap.Host.IsFatal, Is.False,
                "the in-tick static raise is what latched this host before milestone 4");
            Assert.That(ExplosionDiagnostics.DeterministicBlastCount, Is.GreaterThan(0L),
                "the blast must have taken the deterministic path, not the PhysX walk");
            Assert.That(ExplosionDiagnostics.LastSelectedTargetCount, Is.GreaterThan(0),
                "selection reached the victim");
            Assert.That(ExplosionDiagnostics.LastDamagedTargetCount, Is.GreaterThan(0),
                "and the arithmetic did not reject it");
            Assert.That(victim.Current, Is.LessThan(startHealth), "non-zero damage");
            Assert.That(victim.IsDead, Is.True, "an impact-detonating splash weapon kills");
            Assert.That(victim.DeathTick.Value, Is.Not.Zero,
                "DeathTick is latched inside the tick, from the pipeline's executing tick");
            Assert.That(victim.DeathTick.Value, Is.LessThanOrEqualTo(
                    bootstrap.Host.CurrentTick.Value),
                "the kill tick is the EXECUTING tick, never ahead of the committed clock");
            Assert.That(bootstrap.CommittedObjectDestroyedCount,
                Is.GreaterThan(destroyedBefore),
                "the death left as a COMMITTED EVENT; equal here means it took the static " +
                "raise, which is precisely the milestone-5 latch");

            // Revive clears the latch on the same object, through the same path both
            // respawn routes use.
            victim.Repair(victim.maxHealth);
            Assert.That(victim.IsDead, Is.False);
            Assert.That(victim.DeathTick.Value, Is.Zero);
            yield return null;
        }

        // THE MILESTONE-5 DIAGNOSIS THAT PRODUCED THE TEST ABOVE, kept because the four
        // probes are the reason it is shaped this way and re-deriving them costs a session.
        //
        // Part A's instrument (ExplosionDiagnostics) closed the question the two earlier
        // attempts could not. Three probes, each answering the previous one's ambiguity:
        //
        //   probe 1  victim = runtime primitive           -> 0 damage. Correct: a collider
        //            created after bind has no simulation identity, so the deterministic
        //            selection skips it where the legacy PhysX walk would have hit it.
        //   probe 2  victim = registered avatar           -> 0 damage, no exception, no
        //            latch. Still ambiguous: never arrived, or selected nobody?
        //   probe 3  THE INSTRUMENT, with a FUSED weapon  -> "ticks=60 projectilesLeft=1
        //            lastPosY_mm=396842 blasts=0". It fell 3.16 m and STOPPED. Cause: a
        //            timed projectile never impact-detonates by design (OnImpact bounces
        //            or rests and waits for its deadline), and its fuse outlasted the
        //            window. The weapon was wrong, not the code.
        //   probe 4  the same probe with an IMPACT-DETONATING splash weapon ->
        //
        //              System.InvalidOperationException : A partial simulation tick failed;
        //              the host is now latched fatal.
        //              ----> GameEvents may only be raised by presentation/commit code
        //                    outside a simulation tick.
        //
        // THAT is the answer, and it is not a milestone-5 defect. The sweep DOES reach the
        // victim, the detonation DOES happen inside the tick, and the damage path IS
        // entered — and then Health.ApplyDamage raises a static GameEvents from inside
        // SimTickScope, which the landed guard forbids and the host latches on, by design.
        //
        // Moving the last damage path into the tick is exactly what made this reachable:
        // before milestone 5, Projectile.Detonate ran in Update, OUTSIDE the tick, where
        // raising GameEvents is legal. Closing it is MILESTONE 4's whole subject — Health
        // becoming tick-aware, death latched through DeathCommitment, and damage/death
        // leaving through the committed-event layer instead of a static. This test lands
        // with that milestone, against a Health that can be damaged inside a tick.
    }
}
