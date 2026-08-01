using UnityEngine;

namespace Tarsiege
{
    /// <summary>Named world marker projected onto the HUD with a distance readout.</summary>
    public class Waypoint : MonoBehaviour
    {
        public string label = "Waypoint";

        void OnEnable() => RegistryOf<Waypoint>.Register(this);
        void OnDisable() => RegistryOf<Waypoint>.Unregister(this);
    }
}
