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
        [SimField(SimFieldClass.SimConfig)]
        
public float normalSmoothing = 12f;

        [SimField(SimFieldClass.SimConfig)]
        
public float normalSampleRadius = 0.7f;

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

        public void BindWorldQuery(ISimWorldQuery world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (_world != null && !ReferenceEquals(_world, world))
                throw new InvalidOperationException(
                    "GroundProbe world query is already bound.");
            _world = world;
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
            var query = new SimSphereCastQuery(
                SimVectors.ToSim(origin),
                SimVectors.ToSim(Vector3.down),
                radius,
                probeDistance + 0.1f,
                unchecked((uint)GameLayers.GroundMask),
                QueryResultLimit,
                SimInitialOverlapPolicy.Exclude);
            SimQueryResult outcome = World.SphereCast(query, _sphereHits);

            bool hitGround = outcome.Count > 0;
            SimQueryHit hit = hitGround ? _sphereHits[0] : default;
            Grounded = hitGround && hit.Distance <= probeDistance;
            GroundColliderId = Grounded ? hit.ColliderId : default;
            GroundEntityId = Grounded ? hit.EntityId : default;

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

        public void ResetNormal()
        {
            _smoothedNormal = Vector3.up;
            _normal = Vector3.up;
        }
    }
}
