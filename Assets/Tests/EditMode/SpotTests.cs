using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class SpotTests
    {
        GameObject _host;
        GameObject _painter;
        SpotSystem _spots;

        [SetUp]
        public void SetUp()
        {
            RegistryOf<SpotMarker>.Items.Clear();
            _host = new GameObject("SpotSystemHost");
            _spots = _host.AddComponent<SpotSystem>();
            _spots.lingerSeconds = 12f;
            _painter = new GameObject("Painter");
        }

        [TearDown]
        public void TearDown()
        {
            // Marker cleanup goes through the system so the registry stays coherent.
            _spots.Tick(1000f);
            Object.DestroyImmediate(_painter);
            Object.DestroyImmediate(_host);
            RegistryOf<SpotMarker>.Items.Clear();
        }

        [Test]
        public void Paint_RegistersTeamOwnedSpot()
        {
            var spot = _spots.Paint(Team.Beta, _painter, new Vector3(10f, 2f, 30f));

            Assert.IsNotNull(spot);
            Assert.AreEqual(Team.Beta, spot.team);
            Assert.AreEqual(new Vector3(10f, 2f, 30f), spot.transform.position);
            Assert.AreEqual(1, RegistryOf<SpotMarker>.Items.Count);
        }

        [Test]
        public void HeldSpot_NeverExpires_AndStaysAtFullLife()
        {
            var spot = _spots.Paint(Team.Alpha, _painter, Vector3.zero);

            // Two minutes of continuous lasing — far past the 12 s linger.
            for (int i = 0; i < 1200; i++)
            {
                _spots.Paint(Team.Alpha, _painter, Vector3.zero);
                _spots.Tick(0.1f);
            }

            Assert.AreEqual(1, RegistryOf<SpotMarker>.Items.Count);
            Assert.IsTrue(spot.Held);
            Assert.AreEqual(1f, spot.Remaining01, 1e-4f);
        }

        [Test]
        public void ReleasedSpot_LingersThenExpires()
        {
            _spots.Paint(Team.Alpha, _painter, Vector3.zero);

            // ~11 s after the laser leaves: still standing, visibly draining. Deliberately
            // not probed at exactly 12.0 s — accumulating 0.1f steps lands either side of
            // the boundary and would make this test flaky rather than strict.
            for (int i = 0; i < 111; i++) _spots.Tick(0.1f);
            Assert.AreEqual(1, RegistryOf<SpotMarker>.Items.Count);
            Assert.Less(RegistryOf<SpotMarker>.Items[0].Remaining01, 0.15f);

            // Past 12 s: gone.
            _spots.Tick(1.5f);
            Assert.AreEqual(0, RegistryOf<SpotMarker>.Items.Count);
        }

        [Test]
        public void SweepingLaser_MovesTheSpot_InsteadOfLitteringNewOnes()
        {
            var first = _spots.Paint(Team.Alpha, _painter, new Vector3(0f, 0f, 10f));
            _spots.Tick(0.1f);
            var second = _spots.Paint(Team.Alpha, _painter, new Vector3(40f, 5f, 10f));
            _spots.Tick(0.1f);

            Assert.AreSame(first, second, "one painter owns exactly one spot");
            Assert.AreEqual(1, RegistryOf<SpotMarker>.Items.Count);
            Assert.AreEqual(new Vector3(40f, 5f, 10f), first.transform.position);
        }

        [Test]
        public void SeparatePainters_KeepSeparateSpots()
        {
            var other = new GameObject("Painter2");
            try
            {
                _spots.Paint(Team.Alpha, _painter, Vector3.zero);
                _spots.Paint(Team.Alpha, other, new Vector3(100f, 0f, 0f));
                Assert.AreEqual(2, RegistryOf<SpotMarker>.Items.Count);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        // --- Mortar firing solution -------------------------------------------------
        //
        // Mortar.asset values: muzzleSpeed 65, projectileGravity 20, inheritFactor 0.75.

        const float MortarSpeed = 65f;
        const float MortarGravity = 20f;

        [Test]
        public void BallisticAim_ClosedFormTrajectory_HitsTheSpot()
        {
            Vector3 origin = new Vector3(0f, 2f, 0f);
            Vector3 target = new Vector3(90f, -6f, 40f);

            Assert.IsTrue(MathsUtil.BallisticAimDirection(origin, target, Vector3.zero,
                MortarSpeed, MortarGravity, out Vector3 dir, out float t, out _));

            // Exactly the model ProjectileWeaponDef fires and Projectile integrates.
            Vector3 landed = origin + dir * MortarSpeed * t
                             + Vector3.down * (0.5f * MortarGravity * t * t);
            Assert.AreEqual(0f, Vector3.Distance(landed, target), 0.05f);
        }

        [Test]
        public void BallisticAim_CompensatesInheritedVelocity()
        {
            Vector3 origin = new Vector3(0f, 2f, 0f);
            Vector3 target = new Vector3(120f, 0f, 0f);
            // A skiing mortarman: 40 m/s sideways, inherited at the Mortar's 0.75.
            Vector3 inherited = new Vector3(0f, 0f, 40f) * 0.75f;

            Assert.IsTrue(MathsUtil.BallisticAimDirection(origin, target, inherited,
                MortarSpeed, MortarGravity, out Vector3 dir, out float t, out _));

            Vector3 launch = dir * MortarSpeed + inherited;
            Vector3 landed = origin + launch * t
                             + Vector3.down * (0.5f * MortarGravity * t * t);
            Assert.AreEqual(0f, Vector3.Distance(landed, target), 0.05f,
                "drift compensation must converge, not just aim straight at the spot");

            // And it must actually be aiming off-target to do it.
            Vector3 naive = (target - origin).normalized;
            Assert.Greater(Vector3.Angle(dir, naive), 5f);
        }

        [Test]
        public void BallisticAim_MatchesProjectileStepIntegration_WithinSplash()
        {
            Vector3 origin = new Vector3(0f, 2f, 0f);
            Vector3 target = new Vector3(140f, -10f, 0f);

            Assert.IsTrue(MathsUtil.BallisticAimDirection(origin, target, Vector3.zero,
                MortarSpeed, MortarGravity, out Vector3 dir, out float flight, out _));

            // Replay Projectile.Update's semi-implicit Euler at the 60 Hz sim step.
            const float dt = 1f / 60f;
            int steps = Mathf.RoundToInt(flight / dt);
            Vector3 pos = origin;
            Vector3 vel = dir * MortarSpeed;
            for (int i = 0; i < steps; i++)
            {
                vel.y -= MortarGravity * dt;
                pos += vel * dt;
            }

            // Discrete stepping trails the closed form slightly, and the last step lands
            // on a tick boundary rather than exactly at impact. The shell still arrives
            // well inside the Mortar's 10 m splash, which is what "on the paint" means.
            Assert.Less(Vector3.Distance(pos, target), 3f);
        }

        [Test]
        public void BallisticAim_FailsBeyondMaxRange()
        {
            // Flat-ground reach is v²/g = 211 m for the Mortar.
            Vector3 origin = Vector3.zero;
            Assert.IsFalse(MathsUtil.BallisticAimDirection(origin,
                new Vector3(400f, 0f, 0f), Vector3.zero,
                MortarSpeed, MortarGravity, out _, out _, out _));

            Assert.IsTrue(MathsUtil.BallisticAimDirection(origin,
                new Vector3(150f, 0f, 0f), Vector3.zero,
                MortarSpeed, MortarGravity, out _, out _, out _));
        }

        [Test]
        public void BallisticAim_PrefersTheLowArc()
        {
            Assert.IsTrue(MathsUtil.BallisticAimDirection(Vector3.zero,
                new Vector3(100f, 0f, 0f), Vector3.zero,
                MortarSpeed, MortarGravity, out _, out _, out float pitchRad));

            // Two solutions exist; the low one is the sub-45° launch.
            float pitchDeg = pitchRad * Mathf.Rad2Deg;
            Assert.Greater(pitchDeg, 0f);
            Assert.Less(pitchDeg, 45f);
        }
    }
}
