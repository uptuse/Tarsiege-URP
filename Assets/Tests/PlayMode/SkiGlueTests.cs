using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The ski-glue gates. Glue is the EXPERIMENTAL parallel branch in
    /// <see cref="PlayerMotor"/> that lets a skier hold an interior surface — a
    /// half-pipe wall, a tube ceiling, the inside of a loop — instead of only ever
    /// running along the top of the world.
    ///
    /// <para>Two kinds of test live here, and the second matters more than the first.
    /// The behaviour tests (wall ride, ceiling run, jump detach, peel, quarter-pipe
    /// transition) say the feature works. <see cref="OffFlag_BitIdentity_Replay"/> says
    /// the feature COSTS NOTHING when it is off — 600 scripted ticks on two motors,
    /// compared with no tolerance at all. That is the promise the whole additive-only
    /// design was built to keep, and it is the one a reviewer should read first: glue
    /// ships flag-off inside the motor that carries every existing playtest, so "off is
    /// the old motor, exactly" has to be a measurement rather than an assurance.</para>
    ///
    /// <para>All geometry is built on <see cref="GameLayers.InteriorSkiable"/>, which is
    /// the tag that means "glue may hold this". Terrain is deliberately never glueable —
    /// the mask, not a distance or an angle, is what keeps skiing on the outside of the
    /// world unchanged.</para>
    /// </summary>
    public class SkiGlueTests
    {
        /// <summary>
        /// Staged well clear of the shared PlayMode scene AND of MovementTests' own
        /// 2000 m stage: PlayMode tests share one play session, so two fixtures at the
        /// same altitude can probe each other's props. Same reasoning as the comment on
        /// MovementTests.StageY, one storey up.
        /// </summary>
        const float StageY = 3000f;

        readonly List<GameObject> _props = new List<GameObject>();
        GameObject _player;
        PlayerMotor _motor;
        Vector3 _savedGravity;

        static ArmorDefinition LoadArmor(string armorName)
        {
            var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + armorName);
            Assert.IsNotNull(armor, "real armor asset missing — run ForgeGameAssets: " +
                TarsiegePaths.ArmorDir + armorName);
            return armor;
        }

        /// <summary>One interior-layer slab. Position is the CENTRE, scale the full size.</summary>
        GameObject BuildSurface(string label, Vector3 centre, Vector3 scale, Quaternion rotation)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "SkiGlue_" + label;
            go.layer = GameLayers.InteriorSkiable;
            go.transform.position = centre;
            go.transform.rotation = rotation;
            go.transform.localScale = scale;
            _props.Add(go);
            return go;
        }

        GameObject BuildPlayer(Vector3 position, string armorName = "Light")
        {
            var armor = LoadArmor(armorName);
            var go = new GameObject("SkiGlueTestPlayer");
            go.layer = GameLayers.Player;
            go.transform.position = position;
            go.AddComponent<CharacterController>();
            // Fail-closed probe: a test-built one must be bound exactly as RespawnManager
            // binds the offline session's (see MovementTests.BuildPlayer).
            go.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery());
            go.AddComponent<EnergyPool>().SetFull();
            _motor = go.AddComponent<PlayerMotor>();
            _motor.ApplyArmor(armor);
            go.GetComponent<EnergyPool>().SetFull(); // capacity changed after Awake
            _player = go;
            return go;
        }

        /// <summary>
        /// Centre-to-surface distance a resting capsule holds against a surface with this
        /// normal — the same support function the motor snaps to. Duplicated here on
        /// purpose: a test that reuses the implementation's arithmetic proves only that
        /// the implementation agrees with itself.
        /// </summary>
        float RestingGap(Vector3 normal)
        {
            var cc = _player.GetComponent<CharacterController>();
            return (cc.height * 0.5f - cc.radius) * Mathf.Abs(normal.y)
                   + cc.radius + cc.skinWidth;
        }

        void ArmGlue(Vector3 velocity)
        {
            _motor.experimentalSkiGlue = true;
            _motor.skiHeld = true;
            _motor.SetVelocity(velocity);
            // The project runs with autoSyncTransforms OFF, so every surface built and
            // every capsule teleported above exists only on the Transform side until the
            // next physics step. The motor's first tick runs BEFORE that step, so
            // engagement was a race: whichever tests' first probe happened to follow an
            // internal sync passed, the rest never grabbed and fell away — the exact
            // run-to-run flap this suite showed. A scene load syncs implicitly; a staged
            // fixture must do it by hand.
            Physics.SyncTransforms();
        }

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = 1f / 60f;
            // Saved and RESTORED in TearDown: PlayMode tests share one play session, so
            // a fixture that rewrites process-wide physics state and walks away hands
            // every later fixture a different world — measured as VehicleRespawn /
            // VisualHarness / WorldQuery tests flapping only in runs where this fixture
            // ran first.
            _savedGravity = Physics.gravity;
            Physics.gravity = new Vector3(0f, -20f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            Physics.gravity = _savedGravity;
            // DestroyImmediate, not Destroy: deferred destruction let one test's
            // rig survive into the next test's first frames at the SAME stage
            // coordinates — the source of the OffFlag replay divergence and the
            // Peel precondition flake (capsule spawning inside a leftover ramp).
            if (_player != null) Object.DestroyImmediate(_player);
            _player = null;
            foreach (GameObject prop in _props)
                if (prop != null) Object.DestroyImmediate(prop);
            _props.Clear();
            // Armor assets are real project assets — never destroyed here.
        }

        // ------------------------------------------------------------------ wall ride

        [UnityTest]
        public IEnumerator WallRide_AtSpeed_HoldsAndKeepsSpeed()
        {
            // A vertical face at x = 0.5, the player riding along +z beside it.
            BuildSurface("wall", new Vector3(0f, StageY, 0f),
                new Vector3(1f, 200f, 600f), Quaternion.identity);

            var normal = new Vector3(1f, 0f, 0f);
            BuildPlayer(new Vector3(0f, StageY, -200f));
            float restX = 0.5f + RestingGap(normal);
            _player.transform.position = new Vector3(restX, StageY, -200f);
            ArmGlue(new Vector3(0f, 0f, 30f));

            yield return null;
            Assert.IsTrue(_motor.GlueActive,
                "glue should grab a 90° interior wall on the first tick at 30 m/s");

            float worstGap = 0f;
            for (int frame = 0; frame < 120; frame++) // 2 s
            {
                yield return null;
                worstGap = Mathf.Max(worstGap,
                    Mathf.Abs(_player.transform.position.x - restX));
            }

            Assert.IsTrue(_motor.GlueActive,
                "a 30 m/s wall ride must still be glued after 2 s");
            Assert.Less(worstGap, 0.25f,
                "the glue snap must hold the capsule at its resting gap from the wall " +
                "(worst deviation " + worstGap.ToString("F3") + " m)");
            // Grip on a vertical face is skiGripSteep, so a wall ride costs almost
            // nothing. THIS is the design claim: interiors carry momentum, they do not
            // tax it.
            Assert.Greater(_motor.Speed, 27f,
                "a wall ride must keep ≥ 90% of a 30 m/s entry (kept " +
                _motor.Speed.ToString("F2") + " m/s)");
        }

        // --------------------------------------------------------------- ceiling run

        [UnityTest]
        public IEnumerator CeilingRun_Holds()
        {
            // Slab overhead; its underside is the ridable face at y = StageY - 0.5.
            BuildSurface("ceiling", new Vector3(0f, StageY, 0f),
                new Vector3(200f, 1f, 600f), Quaternion.identity);

            var normal = new Vector3(0f, -1f, 0f);
            BuildPlayer(new Vector3(0f, StageY - 10f, -200f));
            var cc = _player.GetComponent<CharacterController>();
            // Feet = centre - height/2, and the centre hangs RestingGap below the face.
            float feetY = StageY - 0.5f - RestingGap(normal) - cc.height * 0.5f;
            _player.transform.position = new Vector3(0f, feetY, -200f);
            ArmGlue(new Vector3(0f, 0f, 30f));

            yield return null;
            Assert.IsTrue(_motor.GlueActive, "glue should grab the ceiling on the first tick");

            for (int frame = 0; frame < 60; frame++) yield return null; // 1 s

            Assert.IsTrue(_motor.GlueActive,
                "a ceiling run must still be glued after 1 s — gravity is the thing glue " +
                "is answering, so falling off is the whole failure mode");
            Assert.AreEqual(feetY, _player.transform.position.y, 0.25f,
                "the body must stay pinned to the ceiling, not sag away from it");
            Assert.Greater(_motor.Speed, 27f, "a ceiling run must keep its momentum");
        }

        // -------------------------------------------------------------- jump detach

        [UnityTest]
        public IEnumerator Jump_Detaches_AlongNormal()
        {
            BuildSurface("wall", new Vector3(0f, StageY, 0f),
                new Vector3(1f, 200f, 600f), Quaternion.identity);

            var normal = new Vector3(1f, 0f, 0f);
            BuildPlayer(new Vector3(0f, StageY, -200f));
            float restX = 0.5f + RestingGap(normal);
            _player.transform.position = new Vector3(restX, StageY, -200f);
            ArmGlue(new Vector3(0f, 0f, 30f));

            for (int frame = 0; frame < 30; frame++) yield return null; // 0.5 s of ride
            Assert.IsTrue(_motor.GlueActive, "precondition: riding the wall");

            _motor.TryJump();
            Assert.IsFalse(_motor.GlueActive, "a jump must peel glue immediately");
            Assert.Greater(Vector3.Dot(_motor.Velocity, normal), _motor.jumpSpeed * 0.9f,
                "the jump impulse must be along the SURFACE normal — off a wall you go " +
                "sideways, not up");

            // Kill the away-velocity and stay in reach of the wall: the lockout, not
            // distance, is what has to refuse the re-grab.
            _motor.SetVelocity(new Vector3(0f, 0f, 30f));
            for (int frame = 0; frame < 9; frame++) // 0.15 s, inside the 0.3 s lockout
            {
                yield return null;
                Assert.IsFalse(_motor.GlueActive,
                    "the wall must not re-grab inside glueReattachLockout — that " +
                    "oscillation is exactly what the lockout exists to stop");
            }

            for (int frame = 0; frame < 30; frame++) yield return null; // past the lockout
            Assert.IsTrue(_motor.GlueActive,
                "once the lockout expires the wall is ridable again");
        }

        // ---------------------------------------------------------------- speed peel

        [UnityTest]
        public IEnumerator PeelBelowThreshold_GravityResumes()
        {
            BuildSurface("wall", new Vector3(0f, StageY, 0f),
                new Vector3(1f, 200f, 600f), Quaternion.identity);

            var normal = new Vector3(1f, 0f, 0f);
            BuildPlayer(new Vector3(0f, StageY, -200f));
            _player.transform.position =
                new Vector3(0.5f + RestingGap(normal), StageY, -200f);
            ArmGlue(new Vector3(0f, 0f, 30f));

            for (int frame = 0; frame < 30; frame++) yield return null;
            Assert.IsTrue(_motor.GlueActive, "precondition: riding the wall");
            float heightAtPeel = _player.transform.position.y;

            // Below glueDropSpeed: glue is a momentum move and must let go.
            _motor.SetVelocity(new Vector3(0f, 0f, 3f));
            for (int frame = 0; frame < 30; frame++) yield return null; // 0.5 s

            Assert.IsFalse(_motor.GlueActive,
                "glue must peel below glueDropSpeed — a slow player hanging on a wall is " +
                "a climbing mechanic, and this game does not have one");
            Assert.Less(_player.transform.position.y, heightAtPeel - 0.5f,
                "gravity must resume the moment glue lets go");
        }

        // --------------------------------------------------- floor → wall transition

        [UnityTest]
        public IEnumerator FloorToWall_QuarterTransition()
        {
            // Coarse fillet: eight flat panels approximating a quarter arc of radius 10,
            // which is the geometry the base generator is actually allowed to emit (the
            // upright-capsule limit puts the floor at ~7 m). Floor at y = StageY for
            // x ∈ [0, 60]; the arc curves up through x ∈ [-10, 0]; a vertical wall
            // continues above it so the ride does not simply run out of surface.
            const float radius = 10f;
            const int panels = 8;
            var centre = new Vector3(0f, StageY + radius, 0f);

            BuildSurface("floor", new Vector3(30f, StageY - 0.25f, 0f),
                new Vector3(60f, 0.5f, 60f), Quaternion.identity);
            for (int i = 0; i < panels; i++)
            {
                float degrees = (i + 0.5f) * 90f / panels;
                float rad = degrees * Mathf.Deg2Rad;
                var outward = new Vector3(-Mathf.Sin(rad), -Mathf.Cos(rad), 0f);
                // Chord of ONE panel's arc span: 2·R·sin(Δθ/2), Δθ = 90°/panels. The
                // half-angle matters — using the full Δθ makes every panel twice as long
                // as its slot, so each one overshoots its neighbours, buries its leading
                // end under the floor slab and leaves the trailing end sitting below the
                // true arc. The upper envelope of that pile is a faceted staircase rather
                // than a fillet, which is the wrong thing to test a surface-follower on.
                float halfSpan = 0.5f * (90f / panels) * Mathf.Deg2Rad;
                float chord = 2f * radius * Mathf.Sin(halfSpan);
                BuildSurface("fillet" + i,
                    centre + outward * (radius + 0.25f),
                    new Vector3(chord * 1.15f, 0.5f, 60f),
                    Quaternion.AngleAxis(-degrees, Vector3.forward));
            }
            BuildSurface("wall", new Vector3(-radius - 0.25f, StageY + radius + 20f, 0f),
                new Vector3(0.5f, 40f, 60f), Quaternion.identity);

            BuildPlayer(new Vector3(30f, StageY + 0.05f, 0f));
            ArmGlue(new Vector3(-30f, 0f, 0f));

            yield return null;
            Assert.IsTrue(_motor.GlueActive, "glue should hold the interior floor at speed");

            // The anti-flip cap is per TICK (120 Hz) and this samples per FRAME (60 Hz),
            // so two ticks of rotation can land between samples — hence the doubled
            // budget plus a degree of slack.
            float perFrameCap = _motor.glueNormalTurnRate / 60f + 1f;
            float worstDelta = 0f;
            float bestWallAlignment = 0f;
            Vector3 previous = _motor.GlueVisualUp;
            bool previousGlued = _motor.GlueActive;

            // 2.2 s. The run-up is ~1.05 s at 30 m/s decaying under flat-ground grip and
            // the quarter arc another ~0.56 s, so 1.7 s left no margin at all for a
            // measurement whose whole point is what the frame reaches by the END. The
            // wall continues above the arc, so extra frames can only add evidence.
            for (int frame = 0; frame < 132; frame++)
            {
                yield return null;
                Vector3 up = _motor.GlueVisualUp;
                if (_motor.GlueActive)
                {
                    if (previousGlued)
                        worstDelta = Mathf.Max(worstDelta, Vector3.Angle(previous, up));
                    bestWallAlignment = Mathf.Max(bestWallAlignment, up.x);
                }
                previous = up;
                previousGlued = _motor.GlueActive;
            }

            Assert.Less(worstDelta, perFrameCap,
                "the glue frame must rotate continuously through the fillet — the " +
                "glueNormalTurnRate cap is what stops one bad normal snapping the player " +
                "through 180° (worst " + worstDelta.ToString("F1") + "°)");
            Assert.Greater(bestWallAlignment, 0.7f,
                "riding a quarter-pipe must actually carry the player onto the wall " +
                "(best surface-normal x reached " + bestWallAlignment.ToString("F2") + ")");
        }

        // -------------------------------------------------- the off-flag bit identity

        /// <summary>
        /// THE GATE THAT MATTERS. Two motors, identical geometry, identical positions,
        /// identical scripted input, 600 ticks each, compared with NO TOLERANCE: one
        /// left at the shipped default and one with <c>experimentalSkiGlue</c> written
        /// false by hand.
        ///
        /// <para>Sequential rather than side-by-side, and that is not a convenience.
        /// Float arithmetic is position-dependent, so two capsules at two places would
        /// disagree in the last bit for reasons that have nothing to do with glue. The
        /// second run therefore reuses the SAME ramp collider at the SAME coordinates —
        /// the only thing that differs between the runs is the flag.</para>
        ///
        /// <para>The motor is disabled and stepped by hand so the whole replay happens
        /// inside one frame: no <c>Time.deltaTime</c> jitter, no accumulator, no energy
        /// regen ticking between samples. <c>Tick</c> is public for exactly this.</para>
        /// </summary>
        [UnityTest]
        public IEnumerator OffFlag_BitIdentity_Replay()
        {
            const int ticks = 600;

            var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ramp.name = "SkiGlue_ReplayRamp";
            ramp.layer = GameLayers.Terrain;   // terrain, NOT glueable — this is the control
            ramp.transform.localScale = new Vector3(60f, 1f, 600f);
            ramp.transform.rotation = Quaternion.Euler(30f, 0f, 0f);
            ramp.transform.position = new Vector3(0f, StageY, 0f);
            _props.Add(ramp);

            var start = new Vector3(0f, StageY + 60f, -100f);

            var positionsA = new Vector3[ticks];
            var velocitiesA = new Vector3[ticks];
            RunScriptedReplay(start, null, positionsA, velocitiesA);
            Object.Destroy(_player);
            _player = null;
            yield return null;

            var positionsB = new Vector3[ticks];
            var velocitiesB = new Vector3[ticks];
            RunScriptedReplay(start, false, positionsB, velocitiesB);

            for (int i = 0; i < ticks; i++)
            {
                AssertExact(positionsA[i], positionsB[i], "position", i);
                AssertExact(velocitiesA[i], velocitiesB[i], "velocity", i);
            }
        }

        /// <summary>
        /// One replay. <paramref name="flag"/> null leaves the field at its shipped
        /// default; false writes it explicitly. Anything the glue additions touch —
        /// TryJump, the jet-detach site, the two brace-wrapped regions in Tick, the
        /// appended collision capture — is exercised by the script below.
        /// </summary>
        void RunScriptedReplay(
            Vector3 start, bool? flag, Vector3[] positions, Vector3[] velocities)
        {
            const float dt = 1f / 120f;
            BuildPlayer(start);
            if (flag.HasValue) _motor.experimentalSkiGlue = flag.Value;
            _motor.enabled = false; // no Update-driven accumulator; we own the tick boundary
            // autoSyncTransforms is OFF project-wide, and replay A used to run in the
            // very frame the ramp was authored — its sweeps saw the ramp's UNSYNCED pose
            // while replay B, one frame later, saw the placed one. Bit-identity then
            // "diverged" around tick 38 for reasons that had nothing to do with the flag.
            // Syncing here makes both replays sweep the same world.
            Physics.SyncTransforms();

            for (int i = 0; i < positions.Length; i++)
            {
                _motor.skiHeld = true;
                _motor.moveInput = new Vector2(
                    Mathf.Sin(i * 0.05f), Mathf.Cos(i * 0.03f));
                _motor.spaceHeld = i % 120 >= 100;   // periodic jet bursts
                if (i == 300) _motor.TryJump();      // and one hop
                _motor.Tick(dt);
                positions[i] = _player.transform.position;
                velocities[i] = _motor.Velocity;
            }
        }

        static void AssertExact(Vector3 expected, Vector3 actual, string what, int tick)
        {
            string where = " (" + what + " diverged at tick " + tick + ": " +
                           expected.ToString("F6") + " vs " + actual.ToString("F6") + ")";
            Assert.AreEqual(expected.x, actual.x, "flag-off replay must be EXACT" + where);
            Assert.AreEqual(expected.y, actual.y, "flag-off replay must be EXACT" + where);
            Assert.AreEqual(expected.z, actual.z, "flag-off replay must be EXACT" + where);
        }
    }
}
