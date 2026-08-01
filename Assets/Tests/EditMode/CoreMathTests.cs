using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class CoreMathTests
    {
        [Test]
        public void InterceptSolver_HeadOnTarget_FindsPositiveTime()
        {
            // Target 100 m ahead, closing at 10 m/s; projectile 80 m/s.
            bool ok = MathsUtil.SolveInterceptTime(Vector3.zero, 80f,
                new Vector3(0, 0, 100), new Vector3(0, 0, -10), out float t);
            Assert.IsTrue(ok);
            Assert.Greater(t, 0f);
            // Projectile travels 80t, target position 100-10t → 80t = 100-10t → t = 1.111
            Assert.AreEqual(100f / 90f, t, 0.01f);
        }

        [Test]
        public void InterceptSolver_CrossingTarget_LeadPointIsAhead()
        {
            Vector3 lead = MathsUtil.LeadPoint(Vector3.zero, 80f,
                new Vector3(0, 0, 100), new Vector3(20, 0, 0));
            Assert.Greater(lead.x, 5f); // must lead in +x
        }

        [Test]
        public void InterceptSolver_TooFastTarget_NoSolutionFallsBack()
        {
            // Target outruns projectile directly away — no intercept.
            bool ok = MathsUtil.SolveInterceptTime(Vector3.zero, 50f,
                new Vector3(0, 0, 100), new Vector3(0, 0, 120), out _);
            Assert.IsFalse(ok);
            // LeadPoint falls back to current position.
            Vector3 lead = MathsUtil.LeadPoint(Vector3.zero, 50f,
                new Vector3(0, 0, 100), new Vector3(0, 0, 120));
            Assert.AreEqual(new Vector3(0, 0, 100), lead);
        }

        [Test]
        public void BallisticLowArc_FlatShot_ReasonablePitch()
        {
            // 100 m flat, speed 65, g 20 → sin(2θ)=g·d/s² = 0.473 → θ ≈ 14.1°
            bool ok = MathsUtil.BallisticLowArc(100f, 0f, 65f, 20f, out float pitch);
            Assert.IsTrue(ok);
            Assert.AreEqual(14.1f, pitch * Mathf.Rad2Deg, 1.5f);
        }

        [Test]
        public void BallisticLowArc_OutOfRange_Fails()
        {
            Assert.IsFalse(MathsUtil.BallisticLowArc(1000f, 0f, 30f, 20f, out _));
        }

        [Test]
        public void EnergyPool_TryDrainRespectsBalance()
        {
            var go = new GameObject("energy");
            try
            {
                var pool = go.AddComponent<EnergyPool>();
                pool.capacity = 100f;
                pool.SetFull();
                Assert.IsTrue(pool.TryDrain(40f));
                Assert.AreEqual(60f, pool.Value, 0.001f);
                Assert.IsFalse(pool.TryDrain(70f));
                Assert.AreEqual(60f, pool.Value, 0.001f);
                float fraction = pool.DrainUpTo(80f);
                Assert.AreEqual(0.75f, fraction, 0.001f);
                Assert.AreEqual(0f, pool.Value, 0.01f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ArmorDefinition_ForbiddenWeaponsRespected()
        {
            var armor = ScriptableObject.CreateInstance<ArmorDefinition>();
            armor.forbiddenWeapons = new[] { "Mortar", "MissileLauncher" };
            Assert.IsFalse(armor.AllowsWeapon("Mortar"));
            Assert.IsTrue(armor.AllowsWeapon("Spinfusor"));
            Object.DestroyImmediate(armor);
        }
    }
}
