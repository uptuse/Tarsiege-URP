using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// HOW A PLAYER THIS PEER DOES NOT DRIVE IS PRESENTED — the three defects the launch lanes
    /// found and deferred, pinned at the only place they can be pinned without a live session.
    ///
    /// <para><b>The common root.</b> <c>NetworkPlayerOwnership</c> turns a remote proxy's
    /// simulation components OFF and lets <c>RemoteSnapshotPresenter</c> write its transform from
    /// interpolated snapshots. Three readers never got the memo: the animation driver kept reading
    /// the disabled <c>PlayerMotor</c>, <c>PlayerAvatar.Update</c> kept re-pinning the proxy's yaw
    /// to a spawn-time value in the Update phase, and <c>SpotHud</c> asked a registry for "the
    /// local player" and got whichever avatar happened to register first. A proxy therefore
    /// rendered in the right PLACE while animating, facing and reporting as something else.</para>
    ///
    /// <para><b>Why predicates and not a session.</b> Host-mode editor evidence is developer
    /// convenience and never evidence for a server-authority claim (root contract, §Gates), so a
    /// PlayMode test that "sees" a proxy animate in a listen host would prove nothing about a
    /// dedicated-server match — in a host every avatar is simulated locally and the proxy path
    /// never runs at all. What CAN be proved here is that each reader resolves the right source,
    /// degrades to its pre-change behaviour when it has nothing, and cannot be talked into
    /// answering from a stranger. The live half belongs to the two-process lane. Same reasoning,
    /// and same shape, as <see cref="V13RemoteAimConsumptionTests"/>.</para>
    /// </summary>
    public sealed class RemoteProxyPresentationTests
    {
        // ------------------------------------------------- defect 1: the animation source gate

        /// <summary>
        /// The three-way answer, exhaustively. A peer that STEPS the motor holds the truth and
        /// outranks the wire; the snapshot answers for a proxy, whose motor is switched off; and
        /// a motor that exists but is neither stepped nor superseded is still read, because that
        /// is exactly what shipped and a fix is not a licence to change unrelated behaviour.
        /// </summary>
        [Test]
        public void TheLocomotionSourceIsSteppedMotorThenSnapshotThenWhateverIsThere()
        {
            Assert.That(
                PlayerAnimationDriver.ResolveLocomotionSource(
                    hasMotor: true, motorIsSteppedLocally: true, bodyMotionIsReplicated: false),
                Is.EqualTo(LocomotionSource.LocalMotor));

            Assert.That(
                PlayerAnimationDriver.ResolveLocomotionSource(
                    hasMotor: true, motorIsSteppedLocally: true, bodyMotionIsReplicated: true),
                Is.EqualTo(LocomotionSource.LocalMotor),
                "a peer that simulates this avatar never needs the wire's copy of it");

            Assert.That(
                PlayerAnimationDriver.ResolveLocomotionSource(
                    hasMotor: true, motorIsSteppedLocally: false, bodyMotionIsReplicated: true),
                Is.EqualTo(LocomotionSource.ReplicatedBody),
                "THE DEFECT: a proxy's motor is present and disabled, and was read anyway");

            Assert.That(
                PlayerAnimationDriver.ResolveLocomotionSource(
                    hasMotor: true, motorIsSteppedLocally: false, bodyMotionIsReplicated: false),
                Is.EqualTo(LocomotionSource.LocalMotor),
                "pre-change behaviour for an avatar with nothing else: stale, and no more stale " +
                "than it already was");

            Assert.That(
                PlayerAnimationDriver.ResolveLocomotionSource(
                    hasMotor: false, motorIsSteppedLocally: false, bodyMotionIsReplicated: true),
                Is.EqualTo(LocomotionSource.ReplicatedBody));

            Assert.That(
                PlayerAnimationDriver.ResolveLocomotionSource(
                    hasMotor: false, motorIsSteppedLocally: false, bodyMotionIsReplicated: false),
                Is.EqualTo(LocomotionSource.None),
                "nothing to animate from, and the driver returns rather than inventing a pose");
        }

        /// <summary>
        /// WHERE THE REPLICATED LOCOMOTION LIVES, and the seam the driver reads. The values are
        /// carried by <c>PlayerMovementState</c> — component 0 of the D-6 baseline — so this
        /// closes the defect at zero protocol cost; what was missing was a place for presentation
        /// to read them from.
        /// </summary>
        [Test]
        public void ReplicatedBodyMotionIsCarriedOnTheAvatarAndFlagsItself()
        {
            var go = new GameObject("proxy-body");
            try
            {
                var avatar = go.AddComponent<PlayerAvatar>();

                Assert.That(avatar.HasReplicatedBodyMotion, Is.False,
                    "an avatar drives its own body until told otherwise");
                Assert.That(avatar.ReplicatedVelocity, Is.EqualTo(Vector3.zero));

                avatar.SetReplicatedBodyMotion(
                    headingDegrees: 135f,
                    velocity: new Vector3(12f, -4f, -30f),
                    grounded: true, skiing: true, jetting: false);

                Assert.That(avatar.HasReplicatedBodyMotion, Is.True);
                Assert.That(avatar.HeadingDegrees, Is.EqualTo(135f).Within(0.0001f));
                Assert.That(avatar.ReplicatedVelocity.x, Is.EqualTo(12f).Within(0.0001f));
                Assert.That(avatar.ReplicatedVelocity.z, Is.EqualTo(-30f).Within(0.0001f));
                Assert.That(avatar.ReplicatedGrounded, Is.True);
                Assert.That(avatar.ReplicatedSkiing, Is.True);
                Assert.That(avatar.ReplicatedJetting, Is.False);

                avatar.ClearReplicatedBodyMotion();

                Assert.That(avatar.HasReplicatedBodyMotion, Is.False);
                Assert.That(avatar.ReplicatedVelocity, Is.EqualTo(Vector3.zero),
                    "a stale velocity must not outlive the player it came from");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// THE SEAM IS NOT A SECOND TRANSFORM WRITER. It records what the body is doing and
        /// nothing else — <c>RemoteSnapshotPresenter</c> writes the proxy's transform in
        /// LateUpdate, once, and this method must not race it. (The pitch seam is the deliberate
        /// exception: it poses the camera rig immediately because the cues read the rig in the
        /// same frame, and the rig has no other writer on a proxy.)
        /// </summary>
        [Test]
        public void ReplicatedBodyMotionDoesNotWriteTheTransform()
        {
            var go = new GameObject("proxy-single-writer");
            try
            {
                var avatar = go.AddComponent<PlayerAvatar>();
                go.transform.rotation = Quaternion.identity;

                avatar.SetReplicatedBodyMotion(
                    90f, Vector3.forward, grounded: false, skiing: false, jetting: true);

                Assert.That(
                    Quaternion.Angle(go.transform.rotation, Quaternion.identity),
                    Is.LessThan(0.001f),
                    "the presenter owns the transform; this seam only reports");
                Assert.That(avatar.HeadingDegrees, Is.EqualTo(90f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// THE AUTHORITY OUTRANKS THE WIRE, and it refuses rather than merely out-prioritises —
        /// the same rule <c>SetReplicatedAimPitch</c> follows, so exactly one body source is live
        /// on one avatar. Feeding a snapshot built FROM the server's own applied command back into
        /// the avatar that produced it would close a loop.
        /// </summary>
        [Test]
        public void ExternalInputRefusesAndClearsAReplicatedBody()
        {
            var go = new GameObject("authority-body");
            try
            {
                var avatar = go.AddComponent<PlayerAvatar>();

                avatar.SetReplicatedBodyMotion(
                    10f, Vector3.one, grounded: true, skiing: true, jetting: true);
                Assert.That(avatar.HasReplicatedBodyMotion, Is.True);

                avatar.SetExternalInput(
                    Vector2.zero, space: false, ski: false, fire: false,
                    yawDegrees: 200f, pitchDegrees: 0f);

                Assert.That(avatar.HasReplicatedBodyMotion, Is.False);
                Assert.That(avatar.HeadingDegrees, Is.EqualTo(200f).Within(0.0001f),
                    "the authority's applied command is the heading");

                avatar.SetReplicatedBodyMotion(
                    10f, Vector3.one, grounded: true, skiing: true, jetting: true);
                Assert.That(avatar.HasReplicatedBodyMotion, Is.False,
                    "the authority is not overridable by its own echo");
                Assert.That(avatar.ReplicatedSkiing, Is.False,
                    "the VALUES go with the flag: an avatar that answers 'skiing' while " +
                    "HasReplicatedBodyMotion is false is two properties disagreeing about one " +
                    "avatar, and the next reader will believe whichever it happens to ask");
                Assert.That(avatar.ReplicatedVelocity, Is.EqualTo(Vector3.zero));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// A non-finite velocity is DROPPED, not clamped: NaN reaching an Animator blend parameter
        /// corrupts the pose for the rest of the session, and a clamped sample would be a
        /// different state presented as the authority's.
        /// </summary>
        [Test]
        public void ANonFiniteBodySampleIsDropped()
        {
            var go = new GameObject("proxy-bounds");
            try
            {
                var avatar = go.AddComponent<PlayerAvatar>();

                avatar.SetReplicatedBodyMotion(
                    45f, new Vector3(3f, 0f, 4f), grounded: true, skiing: false, jetting: false);
                avatar.SetReplicatedBodyMotion(
                    45f, new Vector3(float.NaN, 0f, 0f),
                    grounded: false, skiing: true, jetting: true);

                Assert.That(avatar.ReplicatedVelocity.x, Is.EqualTo(3f).Within(0.0001f),
                    "the last good sample survives a poisoned one");
                Assert.That(avatar.ReplicatedSkiing, Is.False);

                avatar.SetReplicatedBodyMotion(
                    float.PositiveInfinity, Vector3.zero,
                    grounded: false, skiing: true, jetting: false);
                Assert.That(avatar.HeadingDegrees, Is.EqualTo(45f).Within(0.0001f));

                avatar.SetReplicatedBodyMotion(
                    -90f, Vector3.zero, grounded: false, skiing: false, jetting: false);
                Assert.That(avatar.HeadingDegrees, Is.EqualTo(270f).Within(0.0001f),
                    "heading is wrapped into [0, 360) like every other heading in the game");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// THE REPLICATED SKI LEAN, derived from a MEASURED quantity. A proxy's
        /// <c>GroundProbe</c> is never probed — only <c>PlayerMotor.Tick</c> calls it, and a proxy
        /// has no stepped motor — so the local slope reading does not merely go stale for a remote
        /// player, it never exists. Vertical over horizontal speed is the tangent of the path's
        /// descent angle and comes straight out of the replicated velocity.
        /// </summary>
        [Test]
        public void TheReplicatedDownhillTermFollowsTheDescentAndNeverInventsOne()
        {
            Assert.That(
                PlayerAnimationDriver.ReplicatedDownhillTerm(new Vector3(30f, 0f, 0f)),
                Is.EqualTo(0f).Within(0.0001f),
                "a flat run-out leans nobody");

            Assert.That(
                PlayerAnimationDriver.ReplicatedDownhillTerm(new Vector3(30f, -30f, 0f)),
                Is.EqualTo(1f).Within(0.0001f),
                "a 45-degree descent is the full term");

            Assert.That(
                PlayerAnimationDriver.ReplicatedDownhillTerm(new Vector3(30f, 15f, 0f)),
                Is.EqualTo(-0.5f).Within(0.0001f),
                "climbing leans back, exactly as the ground-normal dot does");

            Assert.That(
                PlayerAnimationDriver.ReplicatedDownhillTerm(new Vector3(0f, -40f, 0f)),
                Is.EqualTo(0f).Within(0.0001f),
                "a vertical drop is not a slope: no horizontal motion, no downhill direction");

            Assert.That(
                PlayerAnimationDriver.ReplicatedDownhillTerm(new Vector3(0.5f, -80f, 0f)),
                Is.EqualTo(1f).Within(0.0001f),
                "bounded, so a near-vertical fall cannot fold the spine through the floor");
        }

        // ------------------------------------------------------- defect 2: who writes body yaw

        /// <summary>
        /// EXACTLY ONE YAW WRITER PER COMPOSITION. The authority writes the root from the command
        /// it applied, a proxy's root is written by <c>RemoteSnapshotPresenter</c> in LateUpdate,
        /// and only an avatar that authors its own look writes it from <c>PlayerAvatar.Update</c>.
        ///
        /// <para>The defect this closes was invisible on screen: the presenter wrote LAST, so the
        /// rendered pose was right, while every Update-phase reader of <c>transform</c> — the
        /// animation driver's body-relative VelX/VelZ above all — saw the spawn heading.</para>
        /// </summary>
        [Test]
        public void OnlyALocallyAuthoredBodyWritesItsOwnYaw()
        {
            Assert.That(
                PlayerAvatar.BodyYawIsLocallyAuthored(
                    externalInput: false, bodyMotionIsReplicated: false),
                Is.True, "an offline or owning peer turns its own body");

            Assert.That(
                PlayerAvatar.BodyYawIsLocallyAuthored(
                    externalInput: false, bodyMotionIsReplicated: true),
                Is.False, "THE DEFECT: a proxy re-pinning its frozen spawn yaw every Update");

            Assert.That(
                PlayerAvatar.BodyYawIsLocallyAuthored(
                    externalInput: true, bodyMotionIsReplicated: false),
                Is.False, "the authority writes yaw from the command it applied");

            Assert.That(
                PlayerAvatar.BodyYawIsLocallyAuthored(
                    externalInput: true, bodyMotionIsReplicated: true),
                Is.False);
        }

        /// <summary>
        /// THE COMMAND STREAM IS NOT A LOOP — the yaw half of the rule
        /// <see cref="V13RemoteAimConsumptionTests"/> pins for pitch. <c>YawDegrees</c> is what
        /// <c>NetworkPlayerOwnership</c> quantizes into the outgoing command, so a heading that
        /// arrived over the wire must never reach it; <c>HeadingDegrees</c> is the presentation
        /// question and answers from whoever knows.
        /// </summary>
        [Test]
        public void TheReplicatedHeadingNeverReachesTheOutgoingCommandValue()
        {
            var go = new GameObject("proxy-heading");
            try
            {
                var avatar = go.AddComponent<PlayerAvatar>();

                avatar.SetReplicatedBodyMotion(
                    212f, Vector3.zero, grounded: true, skiing: false, jetting: false);

                Assert.That(avatar.YawDegrees, Is.EqualTo(0f).Within(0.0001f),
                    "YawDegrees is what this peer AUTHORS, and it authored nothing");
                Assert.That(avatar.HeadingDegrees, Is.EqualTo(212f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ----------------------------------------------------- defect 3: which avatar is "me"

        /// <summary>
        /// THE HUD ASKS THE OWNERSHIP-AWARE BINDING, NOT A REGISTRY.
        /// <c>RegistryOf&lt;PlayerAvatar&gt;.Items[0]</c> is "whichever avatar registered first",
        /// which on a client is routinely a remote proxy or a bot — and <c>SpotHud</c> used it as
        /// the local player, so the team filter hid this player's own spots and every mortar
        /// solution was solved from a stranger's muzzle. The registry is deliberately populated
        /// here with the WRONG avatar first, so the test fails if the old read comes back.
        /// </summary>
        [Test]
        public void TheSpotHudViewerIsTheLocalPlayerAndNotTheFirstRegisteredAvatar()
        {
            PlayerAvatar previous = LocalPlayerContext.Avatar;
            // The registry is a static that outlives a test, and this one asserts on its ORDER.
            // Borrowed and handed back rather than cleared outright, so a neighbour that
            // registered something keeps it.
            var borrowed = new List<PlayerAvatar>(RegistryOf<PlayerAvatar>.Items);
            RegistryOf<PlayerAvatar>.Items.Clear();
            var strangerGo = new GameObject("registered-first");
            var localGo = new GameObject("local-player");
            try
            {
                var stranger = strangerGo.AddComponent<PlayerAvatar>();
                var local = localGo.AddComponent<PlayerAvatar>();
                stranger.team = Team.Beta;
                local.team = Team.Alpha;

                RegistryOf<PlayerAvatar>.Register(stranger);
                RegistryOf<PlayerAvatar>.Register(local);
                LocalPlayerContext.Set(local);

                Assert.That(RegistryOf<PlayerAvatar>.Items[0], Is.SameAs(stranger),
                    "precondition: the registry's first entry is not the local player");
                Assert.That(SpotHud.ResolveViewerAvatar(), Is.SameAs(local));
                Assert.That(SpotHud.ResolveViewerAvatar().team, Is.EqualTo(Team.Alpha));

                LocalPlayerContext.Clear(local);
                Assert.That(SpotHud.ResolveViewerAvatar(), Is.Null,
                    "with no local player the HUD shows nothing, rather than somebody else's spots");
            }
            finally
            {
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(strangerGo);
                RegistryOf<PlayerAvatar>.Items.Clear();
                RegistryOf<PlayerAvatar>.Items.AddRange(borrowed);
                LocalPlayerContext.Set(previous);
            }
        }

        /// <summary>
        /// The two rules the wrong viewer corrupted, stated as data: a spot is TEAM-ONLY, and the
        /// draw distance hides it from this HUD without shortening its life for anyone else.
        /// </summary>
        [Test]
        public void ASpotIsDrawnOnlyForItsOwnTeamAndOnlyInRange()
        {
            Assert.That(SpotHud.SpotIsVisibleTo(Team.Alpha, Team.Alpha, 100f, 1200f), Is.True);
            Assert.That(SpotHud.SpotIsVisibleTo(Team.Beta, Team.Alpha, 100f, 1200f), Is.False,
                "a spot is intelligence, and it is never shown to the enemy");
            Assert.That(SpotHud.SpotIsVisibleTo(Team.Neutral, Team.Alpha, 100f, 1200f), Is.False);
            Assert.That(SpotHud.SpotIsVisibleTo(Team.Alpha, Team.Alpha, 1200f, 1200f), Is.True,
                "the boundary is inclusive");
            Assert.That(SpotHud.SpotIsVisibleTo(Team.Alpha, Team.Alpha, 1200.1f, 1200f), Is.False);
        }
    }
}
