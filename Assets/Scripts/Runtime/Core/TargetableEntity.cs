using UnityEngine;

using Tarsiege.Simulation;
namespace Tarsiege
{
    public enum TargetKind
    {
        Infantry,
        GroundVehicle,
        Flyer,
        Deployable,
        BaseStructure
    }

    /// <summary>
    /// Attach to anything turrets/sensors/missiles may target. The single contract
    /// consumed by AI + sensor systems.
    /// </summary>
    public class TargetableEntity : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public Team team = Team.Neutral;
        [SimField(SimFieldClass.SimConfig)] public TargetKind kind = TargetKind.Infantry;
        [Tooltip("Offset from transform.position to aim at (e.g. chest height).")]
        [SimField(SimFieldClass.SimConfig)] public Vector3 aimOffset = Vector3.up;

        public bool IsCloaked { get; private set; }
        public float LastFiredTime { get; set; } = -999f;

        bool _simulationTargetabilityBound;
        bool _simulationFiredRecently;


        Health _health;
        Vector3 _lastPos;
        public Vector3 Velocity { get; private set; }

        public Vector3 AimPoint => transform.position + transform.rotation * aimOffset;
        public bool IsAlive => _health == null || _health.IsAlive;
        public bool FiredRecently => _simulationTargetabilityBound
            ? _simulationFiredRecently
            : LegacyPresentationTime - LastFiredTime < 2f;

        // One legacy wall-clock seam for the offline/presentation fallback. Authoritative
        // sessions bind fired-recently through SetSimulationTargetability instead.
        static float LegacyPresentationTime => Time.time;

        public void MarkFiredForLegacyPresentation() =>
            LastFiredTime = LegacyPresentationTime;

        internal void SetSimulationTargetability(bool cloaked, bool firedRecently)
        {
            _simulationTargetabilityBound = true;
            _simulationFiredRecently = firedRecently;
            IsCloaked = cloaked;
        }


        void Awake()
        {
            _health = GetComponent<Health>();
            _lastPos = transform.position;
        }

        void OnEnable()
        {
            _lastPos = transform.position;
            RegistryOf<TargetableEntity>.Register(this);
        }

        void OnDisable() => RegistryOf<TargetableEntity>.Unregister(this);

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt > 0.0001f)
                Velocity = (transform.position - _lastPos) / dt;
            _lastPos = transform.position;
        }
    }
}
