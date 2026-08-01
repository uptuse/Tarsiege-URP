using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Sensor-jamming field. Registered while active; SensorNetwork queries
    /// RegistryOf&lt;JammerField&gt; to suppress detection inside radius.
    /// </summary>
    public class JammerField : MonoBehaviour
    {
        public float radius = 40f;
        public Team team = Team.Alpha;

        void OnEnable() => RegistryOf<JammerField>.Register(this);
        void OnDisable() => RegistryOf<JammerField>.Unregister(this);
    }
}
