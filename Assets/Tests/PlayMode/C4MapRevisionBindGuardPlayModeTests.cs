using System;
using System.Collections;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Manifest closure step 3, deliverable 3 at the BIND SEAM: the row-6101 drift
    /// cross-check is a claim a composition makes explicitly, and when it is made the
    /// session refuses to bind a map it would hash incorrectly.
    ///
    /// <para>Both halves matter. Keying the check off the loaded scene instead of an
    /// explicit claim was tried first and was wrong — PlayMode enters play in whatever
    /// scene the editor has open, so every unrelated composition inherited a 623-entry
    /// claim it never made and `PhaseC1SimulationHostPlayModeTests` went red. That red
    /// is this guard's planted-failure proof: it fires on real drift, and the opt-in is
    /// what scopes it.</para>
    /// </summary>
    public sealed class C4MapRevisionBindGuardPlayModeTests
    {
        static SimulationContentManifest TestManifest()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(910601),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 6, 1, 0, 1 }));
            return builder.Build();
        }

        [UnityTest]
        public IEnumerator AClaimedMapRevisionThatDoesNotMatchRefusesToBind()
        {
            GameObject compositionObject = null;
            try
            {
                compositionObject = new GameObject("C4MapRevisionClaimed");
                SimulationHostBootstrap bootstrap =
                    compositionObject.AddComponent<SimulationHostBootstrap>();

                // A one-bit mask cannot possibly bind the whole authored map, so the
                // claim below is false by construction — exactly the "stale build
                // output / wrong mask" shape the guard exists to catch.
                bootstrap.ConfigureWorldQueries(1, 1u << 31);
                bootstrap.RequireMapColliderRevisionMatch();

                var thrown = Assert.Throws<MapColliderRevisionDriftException>(
                    () => bootstrap.BindSession(
                        TestManifest(),
                        4242UL,
                        SimulationAuthority.Server,
                        SimulationExecutionMode.Live));
                Assert.That(thrown.Message, Does.Contain("hashed but not bound"));
                Assert.That(thrown.Message, Does.Contain("ForgeColliderIdentity"));
                Assert.That(bootstrap.IsSessionBound, Is.False,
                    "a refused bind must not leave a half-bound session");

                // A refused bind means Start() finds no session and reports the C1
                // fail-closed error. That log IS the correct behaviour here, so it is
                // expected rather than suppressed.
                LogAssert.Expect(
                    LogType.Error,
                    new System.Text.RegularExpressions.Regex(
                        "No canonical SimulationContentManifest"));
                yield return null;
            }
            finally
            {
                if (compositionObject != null)
                    UnityEngine.Object.DestroyImmediate(compositionObject);
            }
        }

        [UnityTest]
        public IEnumerator AnUnclaimedCompositionBindsAndTicksUnaffected()
        {
            GameObject compositionObject = null;
            try
            {
                compositionObject = new GameObject("C4MapRevisionUnclaimed");
                SimulationHostBootstrap bootstrap =
                    compositionObject.AddComponent<SimulationHostBootstrap>();
                bootstrap.ConfigureWorldQueries(1, 1u << 31);

                bootstrap.BindSession(
                    TestManifest(),
                    4243UL,
                    SimulationAuthority.Server,
                    SimulationExecutionMode.Live);
                bootstrap.enabled = false;

                Assert.That(bootstrap.IsSessionBound, Is.True);
                Assert.That(
                    bootstrap.Host.Advance(SimulationHost.TickSeconds),
                    Is.EqualTo(1));

                yield return null;
            }
            finally
            {
                if (compositionObject != null)
                    UnityEngine.Object.DestroyImmediate(compositionObject);
            }
        }

        [UnityTest]
        public IEnumerator TheClaimCannotBeMadeAfterTheSessionBinds()
        {
            GameObject compositionObject = null;
            try
            {
                compositionObject = new GameObject("C4MapRevisionLate");
                SimulationHostBootstrap bootstrap =
                    compositionObject.AddComponent<SimulationHostBootstrap>();
                bootstrap.ConfigureWorldQueries(1, 1u << 31);
                bootstrap.BindSession(
                    TestManifest(),
                    4244UL,
                    SimulationAuthority.Server,
                    SimulationExecutionMode.Live);
                bootstrap.enabled = false;

                Assert.Throws<InvalidOperationException>(
                    () => bootstrap.RequireMapColliderRevisionMatch());

                yield return null;
            }
            finally
            {
                if (compositionObject != null)
                    UnityEngine.Object.DestroyImmediate(compositionObject);
            }
        }
    }
}
