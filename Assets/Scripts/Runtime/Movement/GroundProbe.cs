using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Spherecast grounding with temporal normal smoothing so terrain triangle seams
    /// don't jitter the ski math at speed.
    /// </summary>
    public class GroundProbe : MonoBehaviour
    {
        public float probeDistance = 0.55f;
        public float normalSmoothing = 12f; // slerp rate 1/s

        CharacterController _controller;
        Vector3 _smoothedNormal = Vector3.up;

        public bool Grounded { get; private set; }
        public Vector3 Normal => _smoothedNormal;
        public float GroundAngle { get; private set; }
        public Collider GroundCollider { get; private set; }

        void Awake() => _controller = GetComponent<CharacterController>();

        public void Probe(float dt)
        {
            float radius = _controller.radius * 0.95f;
            Vector3 origin = transform.position + _controller.center
                             - Vector3.up * (_controller.height * 0.5f - radius - 0.1f);

            bool hitGround = Physics.SphereCast(origin, radius, Vector3.down,
                out RaycastHit hit, probeDistance + 0.1f, GameLayers.GroundMask,
                QueryTriggerInteraction.Ignore);

            Grounded = hitGround && hit.distance <= probeDistance;
            GroundCollider = Grounded ? hit.collider : null;

            Vector3 targetNormal = hitGround ? hit.normal : Vector3.up;
            _smoothedNormal = Vector3.Slerp(_smoothedNormal, targetNormal,
                MathsUtil.ExpDamp(normalSmoothing, dt));
            GroundAngle = Vector3.Angle(_smoothedNormal, Vector3.up);
        }

        /// <summary>Snap normal instantly (used on spawn/teleport).</summary>
        public void ResetNormal()
        {
            _smoothedNormal = Vector3.up;
        }
    }
}
