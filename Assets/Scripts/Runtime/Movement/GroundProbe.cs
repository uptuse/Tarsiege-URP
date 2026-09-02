using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    public sealed class GroundProbe : MonoBehaviour
    {
        const ushort QueryResultLimit = 8;

        static readonly Vector2[] SampleOffsets =
        {
            new Vector2(1f, 0f),
            new Vector2(-1f, 0f),
            new Vector2(0f, 1f),
            new Vector2(0f, -1f)
        };

        [SimField(SimFieldClass.SimConfig)]
        
public float probeDistance = 0.55f;

        [Tooltip("Presentation-only slerp rate for VisualNormal. Physics reads Normal.")]
        [SimField(SimFieldClass.Presentation)]
        
public float normalSmoothing = 12f;

        [SimField(SimFieldClass.SimConfig)]

public float normalSampleRadius = 0.7f;

        // The armor's authored stepOffset, pushed by PlayerMotor.ApplyArmor. The reach
        // must derive from this and never from the live controller value: the motor
        // zeroes controller.stepOffset while skiing, and deriving reach from that made
        // the first ski press SHRINK the reach under a capsule still floating at its
        // walk height — reported airborne on the spot, a ~0.3 s fall and a thud on the
        // key whose whole promise is smooth ground contact (F0062). The capsule can
        // rest anywhere up to the authored float regardless of what the controller's
        // step setting is this tick, so the authored value is the honest reach basis.
        [SimField(SimFieldClass.SimConfig)]
        public float restStepOffset;

        [SimField(SimFieldClass.DerivedCache)]
        readonly SimQueryHit[] _sphereHits = new SimQueryHit[QueryResultLimit];

        [SimField(SimFieldClass.DerivedCache)]
        readonly SimQueryHit[] _rayHits = new SimQueryHit[QueryResultLimit];

        [SimField(SimFieldClass.DerivedCache)]
        CharacterController _controller;

        [SimField(SimFieldClass.SimConfig)]
        ISimWorldQuery _world;

        [SimField(SimFieldClass.Presentation)]
        Vector3 _smoothedNormal = Vector3.up;

        [SimField(SimFieldClass.DerivedCache)]
        Vector3 _normal = Vector3.up;

        [field: SimField(SimFieldClass.DerivedCache)]
        public bool Grounded { get; private set; }

        public Vector3 Normal => _normal;
        public Vector3 VisualNormal => _smoothedNormal;

        [field: SimField(SimFieldClass.DerivedCache)]
        public float GroundAngle { get; private set; }

        [field: SimField(SimFieldClass.DerivedCache)]
        public StableColliderId GroundColliderId { get; private set; }

        [field: SimField(SimFieldClass.DerivedCache)]
        public EntityId GroundEntityId { get; private set; }

        public ISimWorldQuery World => _world ?? throw new InvalidOperationException(
            "GroundProbe has no ISimWorldQuery binding.");

        /// <summary>
        /// The binding without the fail-closed throw, for callers that legitimately
        /// run before one exists and have their own answer for that (bot perception
        /// treats "no world" as no line of sight). <see cref="World"/> stays the
        /// default: anything that needs geometry to be correct should still fail.
        /// </summary>
        public ISimWorldQuery WorldOrNull => _world;

        void Awake()
        {
            _controller = GetComponent<CharacterController>();
        }

        [SimField(SimFieldClass.Presentation)]
        uint _lastLoggedDynamicGround;

        /// <summary>
        /// TRACE-SIDE evidence, not gameplay: the one line that proves a simulation query
        /// resolved a hit onto a DYNAMIC collider — a target dummy, a parked vehicle, a
        /// deployed turret — rather than only onto the hashed static map. Every hit
        /// already resolves through <c>SimColliderRegistry.ResolveOrThrow</c>, so a
        /// dynamic entity id here means the registration door and the query path agreed
        /// about a moving thing.
        ///
        /// <para>Deduplicated per probe against the last id logged, because this runs
        /// twice per tick per avatar and an undeduplicated line would produce tens of
        /// thousands of entries (measured elsewhere in this lane). An instance field, not
        /// a static — the Runtime assembly's mutable-static budget is a gate.</para>
        /// </summary>
        void NoteDynamicGroundContact()
        {
            if (!Grounded || GroundEntityId.Value == 0UL)
            {
                _lastLoggedDynamicGround = 0U;
                return;
            }
            if (GroundColliderId.Value == _lastLoggedDynamicGround) return;

            _lastLoggedDynamicGround = GroundColliderId.Value;
            Debug.Log(
                "[SimQuery] dynamic ground contact: collider " +
                GroundColliderId.Value + " entity " + GroundEntityId.Value +
                " probe " + name);
        }

        public void BindWorldQuery(ISimWorldQuery world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (_world != null && !ReferenceEquals(_world, world))
                throw new InvalidOperationException(
                    "GroundProbe world query is already bound.");
            _world = world;
        }

        /// <summary>
        /// Releases a session-owned query without allowing one session to tear down a
        /// binding installed by another owner. A mismatched owner is a no-op; callers
        /// must still use <see cref="BindWorldQuery"/>, whose foreign-world rejection
        /// remains fail-closed.
        /// </summary>
        public bool UnbindWorldQuery(ISimWorldQuery expectedWorld)
        {
            if (expectedWorld == null)
                throw new ArgumentNullException(nameof(expectedWorld));
            if (!ReferenceEquals(_world, expectedWorld)) return false;
            _world = null;
            return true;
        }

        /// <summary>
        /// How far below the cast origin a hit still counts as ground.
        ///
        /// <see cref="probeDistance"/> alone is not enough, because a resting
        /// CharacterController does not touch the surface: it floats by roughly
        /// stepOffset + skinWidth. Measured 2026-08-03 on dead-flat ground, a Medium
        /// rig (stepOffset 0.45, skin 0.06) settles with its feet 0.46 m ABOVE the
        /// collider it is standing on, with nothing in between.
        ///
        /// The cast starts a little above the feet as well, so the distance a
        /// spherecast reports against a surface the controller is resting on is
        /// float + lead, where lead is how far the sphere's lowest point sits above
        /// the feet (0.1 m for the standard feet-at-origin capsule). Against the old
        /// fixed 0.55 that came to 0.56 for Medium and 0.61 for Heavy — both OVER, so
        /// those two armors reported airborne while standing still on flat ground,
        /// and only Light (0.51) squeaked under. That is why the flat-ground movement
        /// tests failed for Medium and the forged prefab and passed for Light, and it
        /// is the likely mechanism behind F0031 (Heavy jet-hopping 2 m in 48 s: a
        /// Heavy that is never grounded gets no ground accel and no ski).
        ///
        /// Deriving the reach from the controller keeps the two in step when armor
        /// changes stepOffset — the failure mode this replaces was a hand-tuned
        /// constant silently falling behind the capsule it was tuned against.
        /// probeDistance stays the floor, so nothing gets a SHORTER reach than before.
        /// </summary>
        float GroundedReach(float castRadius)
        {
            // How high the controller can come to rest above what it stands on. Uses
            // the larger of the authored and live step offsets — see restStepOffset.
            float restFloat = Mathf.Max(_controller.stepOffset, restStepOffset) +
                              _controller.skinWidth;
            // How far the sphere's lowest point starts above the feet, read off the
            // same origin expression Probe uses rather than assumed.
            float sphereLead = _controller.center.y -
                               _controller.height * 0.5f + 0.1f;
            return Mathf.Max(probeDistance, restFloat + sphereLead + 0.05f);
        }

        public void Probe(float dt)
        {
            if (_controller == null)
                _controller = GetComponent<CharacterController>();
            if (_controller == null)
                throw new InvalidOperationException(
                    "GroundProbe requires CharacterController.");

            float radius = _controller.radius * 0.95f;
            Vector3 origin = transform.position + _controller.center -
                             Vector3.up *
                             (_controller.height * 0.5f - radius - 0.1f);
            float reach = GroundedReach(radius);
            var query = new SimSphereCastQuery(
                SimVectors.ToSim(origin),
                SimVectors.ToSim(Vector3.down),
                radius,
                reach + 0.1f,
                unchecked((uint)GameLayers.GroundMask),
                QueryResultLimit,
                SimInitialOverlapPolicy.Exclude);
            SimQueryResult outcome = World.SphereCast(query, _sphereHits);

            bool hitGround = outcome.Count > 0;
            SimQueryHit hit = hitGround ? _sphereHits[0] : default;
            Grounded = hitGround && hit.Distance <= reach;
            GroundColliderId = Grounded ? hit.ColliderId : default;
            GroundEntityId = Grounded ? hit.EntityId : default;
            NoteDynamicGroundContact();

            Vector3 contact = hitGround
                ? SimVectors.ToUnity(hit.Normal)
                : Vector3.up;
            _normal = Grounded
                ? SampleNormal(contact)
                : hitGround ? contact : Vector3.up;
            GroundAngle = Vector3.Angle(_normal, Vector3.up);
            _smoothedNormal = Vector3.Slerp(
                _smoothedNormal,
                _normal,
                MathsUtil.ExpDamp(normalSmoothing, dt));
        }

        Vector3 SampleNormal(Vector3 contact)
        {
            Vector3 sum = contact;
            for (int i = 0; i < SampleOffsets.Length; i++)
            {
                Vector3 point = transform.position +
                                new Vector3(
                                    SampleOffsets[i].x,
                                    0f,
                                    SampleOffsets[i].y) * normalSampleRadius;
                if (SampleGroundAt(World, _rayHits, point, 3f, 6f, out var hit))
                    sum += SimVectors.ToUnity(hit.Normal);
            }

            return sum.sqrMagnitude > 0.0001f ? sum.normalized : contact;
        }

        public static bool SampleGroundAt(
            ISimWorldQuery world,
            SimQueryHit[] results,
            Vector3 worldPosition,
            float up,
            float down,
            out SimQueryHit hit)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (results == null || results.Length == 0)
                throw new ArgumentException(
                    "A non-empty result buffer is required.", nameof(results));
            SimQueryValidation.ValidateFiniteNonNegative(up, nameof(up));
            SimQueryValidation.ValidateFiniteNonNegative(down, nameof(down));

            var query = new SimRaycastQuery(
                SimVectors.ToSim(worldPosition + Vector3.up * up),
                SimVectors.ToSim(Vector3.down),
                up + down,
                unchecked((uint)GameLayers.GroundMask),
                checked((ushort)Math.Min(results.Length, ushort.MaxValue)));
            SimQueryResult result = world.Raycast(query, results);
            if (result.Count == 0)
            {
                hit = default;
                return false;
            }

            hit = results[0];
            return true;
        }

        /// <summary>
        /// ARBITRARY-DIRECTION sibling of <see cref="SampleGroundAt"/>, and the only
        /// addition ski-glue needs from this component.
        ///
        /// <para><see cref="SampleGroundAt"/> is hard-wired to gravity: it lifts the
        /// origin by <c>up</c> and casts straight DOWN against
        /// <see cref="GameLayers.GroundMask"/>. That is exactly right for terrain, and
        /// exactly useless for a surface the player is stuck to sideways or upside
        /// down. This takes the direction and the mask from the caller instead, so the
        /// glue branch can read the wall it is riding along <c>-normal</c> without
        /// pretending the world has an up.</para>
        ///
        /// <para>No new probe state: the caller owns the result buffer, exactly as the
        /// ray path already does, so <c>GroundProbeState</c> stays payload-free.</para>
        /// </summary>
        public static bool SampleSurfaceAlong(
            ISimWorldQuery world,
            SimQueryHit[] results,
            Vector3 origin,
            Vector3 castDir,
            float maxDistance,
            int layerMask,
            out SimQueryHit hit)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (results == null || results.Length == 0)
                throw new ArgumentException(
                    "A non-empty result buffer is required.", nameof(results));
            if (castDir.sqrMagnitude < 1e-12f)
                throw new ArgumentException(
                    "A non-zero cast direction is required.", nameof(castDir));
            SimQueryValidation.ValidateFiniteNonNegative(maxDistance, nameof(maxDistance));

            var query = new SimRaycastQuery(
                SimVectors.ToSim(origin),
                SimVectors.ToSim(castDir.normalized),
                maxDistance,
                unchecked((uint)layerMask),
                checked((ushort)Math.Min(results.Length, ushort.MaxValue)));
            SimQueryResult result = world.Raycast(query, results);
            if (result.Count == 0)
            {
                hit = default;
                return false;
            }

            hit = results[0];
            return true;
        }

        /// <summary>
        /// Spherecast twin of <see cref="SampleSurfaceAlong"/>, with an EXPLICIT radius.
        ///
        /// <para>A ray reads one point; a curved interior read by one point chatters
        /// across every triangle seam of a lofted tube. The sphere averages the seam
        /// away, which is the same reason <see cref="Probe"/> spherecasts rather than
        /// raycasts for the ground. Radius is a parameter and not derived from the
        /// controller because the caller (glue) casts from the capsule CENTRE and must
        /// pick a radius small enough that the sphere does not start already
        /// overlapping the surface it is asking about — the initial-overlap policy is
        /// <see cref="SimInitialOverlapPolicy.Exclude"/>, so an overlapping start
        /// silently reports nothing.</para>
        /// </summary>
        public static bool SampleSurfaceSphereAlong(
            ISimWorldQuery world,
            SimQueryHit[] results,
            Vector3 origin,
            Vector3 castDir,
            float radius,
            float maxDistance,
            int layerMask,
            out SimQueryHit hit)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (results == null || results.Length == 0)
                throw new ArgumentException(
                    "A non-empty result buffer is required.", nameof(results));
            if (castDir.sqrMagnitude < 1e-12f)
                throw new ArgumentException(
                    "A non-zero cast direction is required.", nameof(castDir));
            SimQueryValidation.ValidateFiniteNonNegative(maxDistance, nameof(maxDistance));

            var query = new SimSphereCastQuery(
                SimVectors.ToSim(origin),
                SimVectors.ToSim(castDir.normalized),
                radius,
                maxDistance,
                unchecked((uint)layerMask),
                checked((ushort)Math.Min(results.Length, ushort.MaxValue)),
                SimInitialOverlapPolicy.Exclude);
            SimQueryResult result = world.SphereCast(query, results);
            if (result.Count == 0)
            {
                hit = default;
                return false;
            }

            hit = results[0];
            return true;
        }

        public void ResetNormal()
        {
            _smoothedNormal = Vector3.up;
            _normal = Vector3.up;
        }
    }
}
