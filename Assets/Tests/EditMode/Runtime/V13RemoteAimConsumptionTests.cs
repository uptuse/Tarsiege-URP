using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// v13 CONSUMPTION — the decision surfaces that turn the newly replicated
    /// <c>AvatarBaselineFull.PitchUnits</c> / <c>AvatarStateDelta.PitchUnits</c> into something a
    /// player can see.
    ///
    /// <para><b>What the bump did and did not do.</b> Commit 2952808f put a <c>short</c> aim pitch
    /// on the wire, the server writes it from the validated command, and
    /// <c>BaselineApplySystem</c> restores it. Nothing consumed it: remote proxies still rendered
    /// yaw-only, so every observer saw every other player aiming dead level while the damage
    /// arrived from somewhere else entirely. These tests pin the three consumers — the posed aim
    /// rig, the beam line, the tracer — at the only place they can be pinned without a live
    /// session: the pure predicates each one branches on.</para>
    ///
    /// <para><b>Why predicates and not a session.</b> Local host-mode editor evidence is
    /// developer convenience and never evidence for a server-authority claim (root contract,
    /// §Gates), so a PlayMode test that "sees" a proxy pitch in a listen host would prove nothing
    /// about a dedicated-server match. What CAN be proved here is that each consumer refuses
    /// correctly, defaults to its pre-v13 behaviour, and cannot be talked into drawing from a
    /// direction it does not have. The live half belongs to the two-process lane.</para>
    ///
    /// <para><b>The one asymmetry worth stating.</b> Every predicate below fails CLOSED to the
    /// exact behaviour that shipped before the bump. That is deliberate: a proxy that has not yet
    /// received a baseline, and a beam or gun wielded by something that is not a
    /// <c>PlayerAvatar</c> at all — a turret, a vehicle gun — have no replicated elevation and
    /// never will, and for them the pre-v13 refusal is still the right answer.</para>
    /// </summary>
    public sealed class V13RemoteAimConsumptionTests
    {
        // ---------------------------------------------------------------- the aim source gate

        /// <summary>
        /// The three-way answer, exhaustively. Locally-authored aim wins over the wire because a
        /// peer that produces the look input holds the real rig; the replicated pitch answers for
        /// everyone else; and with neither, the source is <c>YawOnly</c> — which downstream means
        /// NO tracer rather than a flat one.
        /// </summary>
        [Test]
        public void TheAimSourceIsLocalThenReplicatedThenNothing()
        {
            Assert.That(
                ReplicatedWeaponFireCue.ResolveAimSource(
                    aimIsLocallyAuthored: true, aimIsReplicated: false),
                Is.EqualTo(FireCueAimSource.LocalAim));

            Assert.That(
                ReplicatedWeaponFireCue.ResolveAimSource(
                    aimIsLocallyAuthored: true, aimIsReplicated: true),
                Is.EqualTo(FireCueAimSource.LocalAim),
                "a peer that authors the aim never needs the wire's copy of it");

            Assert.That(
                ReplicatedWeaponFireCue.ResolveAimSource(
                    aimIsLocallyAuthored: false, aimIsReplicated: true),
                Is.EqualTo(FireCueAimSource.ReplicatedAim));

            Assert.That(
                ReplicatedWeaponFireCue.ResolveAimSource(
                    aimIsLocallyAuthored: false, aimIsReplicated: false),
                Is.EqualTo(FireCueAimSource.YawOnly),
                "pre-v13 state: heading alone, which is not a direction");
        }

        /// <summary>
        /// THE REFUSAL THAT SURVIVED THE BUMP. A yaw-only aim draws no tracer, because a tracer
        /// along a flattened forward vector is wrong for every shot taken up or down a hill —
        /// which in a momentum shooter is most of them — and a wrong tracer reads worse than none.
        /// v13 removes the CAUSE of that refusal for ordinary proxies; it does not soften the
        /// refusal itself.
        /// </summary>
        [Test]
        public void AYawOnlyAimDrawsNoTracerAtAnyWeapon()
        {
            Assert.That(
                ReplicatedWeaponFireCue.TracerIsDrawable(
                    FireCueAimSource.YawOnly, weaponIsHitscan: true),
                Is.False);
            Assert.That(
                ReplicatedWeaponFireCue.TracerIsDrawable(
                    FireCueAimSource.YawOnly, weaponIsHitscan: false),
                Is.False);
        }

        /// <summary>
        /// Only HITSCAN weapons get a streak. A projectile is its own visible, replicated object
        /// travelling at a speed the player reads as lead — drawing an instantaneous line to it
        /// would put a second, faster ghost of the same shot on screen.
        /// </summary>
        [Test]
        public void OnlyHitscanWeaponsDrawATracer()
        {
            foreach (FireCueAimSource aim in
                     new[] { FireCueAimSource.LocalAim, FireCueAimSource.ReplicatedAim })
            {
                Assert.That(
                    ReplicatedWeaponFireCue.TracerIsDrawable(aim, weaponIsHitscan: true),
                    Is.True, aim.ToString());
                Assert.That(
                    ReplicatedWeaponFireCue.TracerIsDrawable(aim, weaponIsHitscan: false),
                    Is.False, aim.ToString());
            }
        }

        // ------------------------------------------------------------------- the impact gate

        /// <summary>
        /// THE LINE THIS WORK DOES NOT CROSS. The tracer endpoint is a client-side raycast, and it
        /// is NOT the authoritative hit: the server's ray carried a spread offset from the seeded
        /// <c>RngStream.WeaponSpread</c>, which is not replicated, and resolved a few ticks
        /// earlier against uninterpolated colliders. On rock that disagreement is a few
        /// centimetres of dust nobody can measure. On a PLAYER it would be a hit spark on a body
        /// that may not have been hit — a cue answering the one question a duel turns on, from a
        /// guess. Damage keeps arriving the only honest way it can: as replicated health.
        /// </summary>
        [Test]
        public void AnImpactSparkIsNeverDrawnOnACharacter()
        {
            Assert.That(
                ReplicatedWeaponFireCue.ImpactIsDrawable(
                    FireCueAimSource.ReplicatedAim, weaponIsHitscan: true,
                    hitSomething: true, surface: SurfaceKind.Character),
                Is.False);

            Assert.That(
                ReplicatedWeaponFireCue.ImpactIsDrawable(
                    FireCueAimSource.LocalAim, weaponIsHitscan: true,
                    hitSomething: true, surface: SurfaceKind.Character),
                Is.False,
                "the shooter's own client is no better informed about the server's spread");
        }

        /// <summary>
        /// Everything that is not a player body does get its spark, and a ray that reached
        /// nothing gets none — there is no surface at the far end of a miss to put one on.
        /// </summary>
        [Test]
        public void AnImpactSparkIsDrawnOnTheWorldAndNotOnAMiss()
        {
            foreach (SurfaceKind surface in new[]
                     {
                         SurfaceKind.Default, SurfaceKind.Soil, SurfaceKind.Grass,
                         SurfaceKind.Rock, SurfaceKind.Armor, SurfaceKind.Shield
                     })
            {
                Assert.That(
                    ReplicatedWeaponFireCue.ImpactIsDrawable(
                        FireCueAimSource.ReplicatedAim, weaponIsHitscan: true,
                        hitSomething: true, surface: surface),
                    Is.True, surface.ToString());
            }

            Assert.That(
                ReplicatedWeaponFireCue.ImpactIsDrawable(
                    FireCueAimSource.ReplicatedAim, weaponIsHitscan: true,
                    hitSomething: false, surface: SurfaceKind.Rock),
                Is.False);
        }

        /// <summary>
        /// The impact gate is strictly narrower than the tracer gate — it can never draw where the
        /// tracer would not. Asserted across the whole product rather than by inspection, because
        /// the two predicates are separate methods and could drift apart.
        /// </summary>
        [Test]
        public void TheImpactGateIsAStrictSubsetOfTheTracerGate()
        {
            foreach (FireCueAimSource aim in new[]
                     {
                         FireCueAimSource.YawOnly, FireCueAimSource.LocalAim,
                         FireCueAimSource.ReplicatedAim
                     })
            foreach (bool hitscan in new[] { true, false })
            foreach (bool hitSomething in new[] { true, false })
            foreach (SurfaceKind surface in new[] { SurfaceKind.Rock, SurfaceKind.Character })
            {
                if (!ReplicatedWeaponFireCue.ImpactIsDrawable(
                        aim, hitscan, hitSomething, surface))
                    continue;
                Assert.That(
                    ReplicatedWeaponFireCue.TracerIsDrawable(aim, hitscan), Is.True,
                    $"{aim}/{hitscan}/{hitSomething}/{surface} drew an impact with no tracer");
            }
        }

        // ------------------------------------------------------ the avatar's pitch access point

        /// <summary>
        /// WHERE THE RESTORED PITCH LIVES, and the seam every consumer reads. A remote proxy has
        /// no look device — <c>NetworkPlayerOwnership</c> disables its <c>PlayerInputRelay</c> —
        /// so without this the avatar's own pitch is frozen at zero forever and its camera rig,
        /// which carries the muzzle, points at the horizon.
        ///
        /// <para>The rig is asserted directly because it is the actual product: posing it is what
        /// makes the 3P chest tilt (<c>PlayerAnimationDriver.AimPitch01</c>), the 3P weapon point
        /// (<c>AimWeaponSocket</c>), the beam line resolve and the tracer fly — four consumers off
        /// one transform.</para>
        /// </summary>
        [Test]
        public void ReplicatedPitchPosesTheCameraRigAndFlagsItself()
        {
            var go = new GameObject("v13-proxy");
            try
            {
                var rig = new GameObject("CameraRig");
                rig.transform.SetParent(go.transform, false);
                var avatar = go.AddComponent<PlayerAvatar>();
                avatar.cameraRig = rig.transform;

                Assert.That(avatar.HasReplicatedAimPitch, Is.False,
                    "an avatar authors its own pitch until told otherwise");
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(0f).Within(0.0001f));

                avatar.SetReplicatedAimPitch(-35f);

                Assert.That(avatar.HasReplicatedAimPitch, Is.True);
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(-35f).Within(0.0001f));
                Assert.That(NormalizedPitch(rig.transform), Is.EqualTo(-35f).Within(0.01f),
                    "applied immediately, not deferred to the next Update: the publisher runs " +
                    "in LateUpdate and the cues read the rig in the same frame");

                avatar.ClearReplicatedAimPitch();
                Assert.That(avatar.HasReplicatedAimPitch, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// THE COMMAND STREAM IS NOT A LOOP. <c>PitchDegrees</c> is the value
        /// <c>NetworkPlayerOwnership</c> quantizes into the outgoing command; <c>AimPitchDegrees</c>
        /// is the presentation question. Keeping them separate is what stops a received pitch from
        /// being echoed back as if it were fresh input — the reason this is two properties and not
        /// one. <c>NetworkPlayerOwnership.PublishRemoteBaselineSample</c> guards the owner case
        /// upstream as well; this is the second lock on the same door.
        /// </summary>
        [Test]
        public void TheReplicatedPitchNeverReachesTheOutgoingCommandValue()
        {
            var go = new GameObject("v13-owner");
            try
            {
                var rig = new GameObject("CameraRig");
                rig.transform.SetParent(go.transform, false);
                var avatar = go.AddComponent<PlayerAvatar>();
                avatar.cameraRig = rig.transform;

                avatar.SetReplicatedAimPitch(-35f);

                Assert.That(avatar.PitchDegrees, Is.EqualTo(0f).Within(0.0001f),
                    "PitchDegrees is what this peer AUTHORS, and it authored nothing");
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(-35f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// The AUTHORITY outranks the wire. Once external input is bound — the server applying a
        /// validated command — a replicated echo is refused outright rather than merely
        /// out-prioritised, so exactly one pitch source is ever live on one avatar.
        /// </summary>
        [Test]
        public void ExternalInputRefusesAndClearsAReplicatedPitch()
        {
            var go = new GameObject("v13-authority");
            try
            {
                var rig = new GameObject("CameraRig");
                rig.transform.SetParent(go.transform, false);
                var avatar = go.AddComponent<PlayerAvatar>();
                avatar.cameraRig = rig.transform;

                avatar.SetReplicatedAimPitch(-35f);
                Assert.That(avatar.HasReplicatedAimPitch, Is.True);

                avatar.SetExternalInput(
                    Vector2.zero, space: false, ski: false, fire: false,
                    yawDegrees: 90f, pitchDegrees: 12f);

                Assert.That(avatar.HasReplicatedAimPitch, Is.False);
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(12f).Within(0.0001f));

                avatar.SetReplicatedAimPitch(-35f);
                Assert.That(avatar.HasReplicatedAimPitch, Is.False,
                    "the authority's own command is not overridable by its own echo");
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(12f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// Bounded to the same ±89° band as every other pitch in the game
        /// (<c>PlayerCommand.MaxPitchUnits</c> quantizes exactly that band), and non-finite values
        /// are dropped rather than folded — a NaN reaching a <c>Quaternion.Euler</c> corrupts the
        /// rig for the rest of the session.
        /// </summary>
        [Test]
        public void ReplicatedPitchIsClampedAndRefusesNonFiniteValues()
        {
            var go = new GameObject("v13-bounds");
            try
            {
                var rig = new GameObject("CameraRig");
                rig.transform.SetParent(go.transform, false);
                var avatar = go.AddComponent<PlayerAvatar>();
                avatar.cameraRig = rig.transform;

                avatar.SetReplicatedAimPitch(4000f);
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(89f).Within(0.0001f));

                avatar.SetReplicatedAimPitch(-4000f);
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(-89f).Within(0.0001f));

                avatar.SetReplicatedAimPitch(float.NaN);
                Assert.That(avatar.AimPitchDegrees, Is.EqualTo(-89f).Within(0.0001f),
                    "a non-finite sample is dropped, leaving the last good pose in place");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// THE WHOLE BAND SURVIVES THE ROUND TRIP. The quantizer is 1/256°, so the worst error a
        /// consumer can inherit from the wire is half a unit — under 0.002°, which at the repair
        /// tool's 15 m range is well under half a millimetre of endpoint. Pinned because the whole
        /// argument for consuming the value is that it is accurate enough to draw with.
        /// </summary>
        [Test]
        public void TheQuantizedPitchIsAccurateEnoughToDrawWith()
        {
            foreach (float degrees in new[] { -89f, -47.3f, -0.5f, 0f, 12.75f, 60f, 89f })
            {
                var units = (short)Mathf.RoundToInt(
                    Mathf.Clamp(degrees, -89f, 89f) / PlayerCommand.PitchDegreesPerUnit);
                Assert.That(Mathf.Abs(units), Is.LessThanOrEqualTo(PlayerCommand.MaxPitchUnits),
                    $"{degrees} left the band the wire encodes");

                float restored = units * PlayerCommand.PitchDegreesPerUnit;
                Assert.That(restored, Is.EqualTo(degrees).Within(
                    PlayerCommand.PitchDegreesPerUnit * 0.5f + 1e-4f), degrees.ToString());
            }
        }

        static float NormalizedPitch(Transform rig)
        {
            float pitch = rig.localEulerAngles.x;
            return pitch > 180f ? pitch - 360f : pitch;
        }
    }
}
