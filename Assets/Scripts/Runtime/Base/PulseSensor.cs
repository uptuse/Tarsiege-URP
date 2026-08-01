using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// A sensor node feeding SensorNetwork. Base sensors carry Health + PoweredObject;
    /// deployed sensor packs may omit either (both optional).
    /// </summary>
    public class PulseSensor : MonoBehaviour
    {
        public float radius = 300f;
        public Team team = Team.Alpha;
        [Tooltip("Motion sensor: only detects movers above the threshold, but sees cloaked ones.")]
        public bool motionOnly = false;
        public float motionThreshold = 4f;
        [Tooltip("Optional rotating dish child.")]
        public Transform dish;
        public float dishSpinSpeed = 30f; // deg/s

        Health _health;
        PoweredObject _powered;

        public bool IsOperational =>
            (_health == null || _health.IsAlive) &&
            (_powered == null || _powered.IsPowered);

        void Awake()
        {
            _health = GetComponent<Health>();
            _powered = GetComponent<PoweredObject>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;
        }

        void OnEnable() => RegistryOf<PulseSensor>.Register(this);
        void OnDisable() => RegistryOf<PulseSensor>.Unregister(this);

        void Update()
        {
            if (dish != null && IsOperational)
                dish.Rotate(0f, dishSpinSpeed * Time.deltaTime, 0f, Space.Self);
        }
    }
}
