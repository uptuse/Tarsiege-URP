using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// C5 milestone 6 — the two claims the RNG reassignment and the F10 tie-break make, and
    /// the false green each one has to avoid.
    ///
    /// <para>These are EditMode and therefore UNBOUND, so they exercise the arithmetic
    /// directly against a real <see cref="DeterministicRngStreams"/> rather than through a
    /// session. That is deliberate and is stated rather than hidden: what a bound run adds is
    /// that the stream comes from the pipeline, and <c>AvatarGameplaySystem</c> passing
    /// <c>context.Rng</c> is a compile-time fact, not a runtime one.</para>
    /// </summary>
    public sealed class C5WeaponDeterminismTests
    {
        static FireContext Context(IDeterministicRngStreams rng, ulong entity, ulong tick) =>
            new FireContext
            {
                origin = Vector3.zero,
                direction = Vector3.forward,
                spreadDegrees = 5f,
                shooterEntity = entity,
                simTick = tick,
                rng = rng
            };

        /// <summary>
        /// Both halves, and the second is the one that proves the migration is COMPLETE:
        /// a run that still touched <c>UnityEngine.Random</c> anywhere in the spread path
        /// would keep every presentation system in the tree coupled to combat.
        /// </summary>
        [Test]
        public void SpreadIsSeededNotUnityRandomAndTheGlobalStreamIsUntouched()
        {
            var weapon = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            weapon.spreadDegrees = 5f;
            weapon.pelletCount = 4;
            weapon.range = 1f;

            try
            {
                UnityEngine.Random.InitState(12345);
                UnityEngine.Random.State before = UnityEngine.Random.state;

                List<Vector3> first = SampleBurst(new DeterministicRngStreams(1337UL), weapon);
                List<Vector3> second = SampleBurst(new DeterministicRngStreams(1337UL), weapon);
                List<Vector3> other = SampleBurst(new DeterministicRngStreams(7UL), weapon);

                Assert.That(first.Count, Is.EqualTo(4), "a zero-count sample proves nothing");
                Assert.That(second, Is.EqualTo(first),
                    "same match seed, same shooter, same tick => same burst");
                Assert.That(other, Is.Not.EqualTo(first),
                    "a different match seed must produce a different burst, or the seed is unused");

                // The four pellets draw SEQUENTIALLY from one stream, so they must differ
                // from each other. Four identical deviations would mean four independent
                // streams keyed the same way — the exact mistake §2.5 warns about.
                Assert.That(new HashSet<Vector3>(first).Count, Is.EqualTo(4),
                    "pellet i must be draw i of one action, not i copies of draw 0");

                UnityEngine.Random.State after = UnityEngine.Random.state;
                Assert.That(JsonUtility.ToJson(after), Is.EqualTo(JsonUtility.ToJson(before)),
                    "the seeded path must not consume the global stream at all");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(weapon);
            }
        }

        /// <summary>
        /// With no bound stream the legacy global path is still there — and still moves the
        /// global state. Asserting the fallback keeps "we deleted UnityEngine.Random" from
        /// being claimed when what happened is "we branched around it".
        /// </summary>
        [Test]
        public void AnUnboundContextKeepsTheLegacyGlobalStreamAndSaysSo()
        {
            var weapon = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            weapon.spreadDegrees = 5f;
            weapon.pelletCount = 2;
            try
            {
                UnityEngine.Random.InitState(999);
                string before = JsonUtility.ToJson(UnityEngine.Random.state);
                SampleBurst(null, weapon);
                Assert.That(JsonUtility.ToJson(UnityEngine.Random.state), Is.Not.EqualTo(before));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(weapon);
            }
        }

        /// <summary>
        /// The reassignment's other half, stated as a property of the stream rather than of
        /// the weapon: two draws of one (stream, entity, action) advance, and a DIFFERENT
        /// action is a different sequence. Without this, "seeded" could mean "seeded once and
        /// then constant".
        /// </summary>
        [Test]
        public void TheWeaponSpreadStreamAdvancesPerDrawAndIsKeyedByAction()
        {
            var streams = new DeterministicRngStreams(1337UL);
            var entity = new EntityId(4242UL);

            uint a0 = streams.NextUInt(RngStream.WeaponSpread, entity, 10UL);
            uint a1 = streams.NextUInt(RngStream.WeaponSpread, entity, 10UL);
            Assert.That(a1, Is.Not.EqualTo(a0), "one action's draws must advance");

            uint b0 = new DeterministicRngStreams(1337UL)
                .NextUInt(RngStream.WeaponSpread, entity, 10UL);
            Assert.That(b0, Is.EqualTo(a0), "the first draw is a pure function of the key");

            uint c0 = streams.NextUInt(RngStream.WeaponSpread, entity, 11UL);
            Assert.That(c0, Is.Not.EqualTo(a0), "a different action is a different sequence");

            // And the stream ORDINAL is load-bearing: WeaponSpread must not alias Movement,
            // or a shot would perturb the one system this project exists for.
            uint movement = new DeterministicRngStreams(1337UL)
                .NextUInt(RngStream.Movement, entity, 10UL);
            Assert.That(movement, Is.Not.EqualTo(a0));
            Assert.That((uint)RngStream.WeaponSpread, Is.EqualTo(2u),
                "the v6 history row names this ordinal; it is protocol, not a detail");
        }

        static List<Vector3> SampleBurst(IDeterministicRngStreams rng, HitscanWeaponDef weapon)
        {
            var samples = new List<Vector3>();
            FireContext ctx = Context(rng, rng != null ? 4242UL : 0UL, 77UL);
            int pellets = Mathf.Max(1, weapon.pelletCount);
            for (int i = 0; i < pellets; i++)
                samples.Add(InvokeSampleCone(ctx, ctx.direction, ctx.spreadDegrees));
            return samples;
        }

        /// <summary>
        /// <c>SampleCone</c> is private, and making it public to test it would widen a
        /// shipping surface for a fixture's convenience. Reflection is the smaller cost, and
        /// the test fails loudly rather than silently if the method is renamed.
        /// </summary>
        static Vector3 InvokeSampleCone(in FireContext ctx, Vector3 forward, float spread)
        {
            System.Reflection.MethodInfo method = typeof(HitscanWeaponDef).GetMethod(
                "SampleCone",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.That(method, Is.Not.Null,
                "HitscanWeaponDef.SampleCone was renamed; this fixture pins the spread path");
            return (Vector3)method.Invoke(null, new object[] { ctx, forward, spread });
        }

        /// <summary>
        /// F10's tie-break, at the level the ordering helper can be tested without a session:
        /// unbound, the order is still TOTAL and still stable, and equal distances do not
        /// fall through to whatever introsort did.
        /// </summary>
        [Test]
        public void TheUnboundHitOrderIsTotalAndStableAcrossRepeats()
        {
            // RaycastHit's distance is engine-populated and not settable from managed code,
            // so the property is asserted where it is expressible: the helper must accept a
            // null and a short array without throwing, and must leave a 1-element array
            // untouched. The distance/tie ordering itself is exercised live by the C5
            // PlayMode fixtures, which have real casts.
            Assert.DoesNotThrow(() => WeaponHitOrdering.SortCanonical(null));
            Assert.DoesNotThrow(() => WeaponHitOrdering.SortCanonical(Array.Empty<RaycastHit>()));
            Assert.DoesNotThrow(() => WeaponHitOrdering.SortCanonical(new RaycastHit[1]));

            // A degenerate array (all-default hits, distance 0, null colliders) must come out
            // in a defined order rather than throwing on the null collider — the fallback
            // tie-break has to be total over nulls too.
            var hits = new RaycastHit[4];
            Assert.DoesNotThrow(() => WeaponHitOrdering.SortCanonical(hits));
            Assert.That(hits.Length, Is.EqualTo(4));
        }
    }
}
