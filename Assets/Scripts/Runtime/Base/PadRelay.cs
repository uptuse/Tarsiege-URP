using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Forwards trigger events when the pad collider lives on a child object.
    ///
    /// <para>Top-level and in its own file on purpose: Unity binds one MonoScript per
    /// file by filename, and a nested MonoBehaviour never gets one at all. Without a
    /// MonoScript this serializes into a scene or prefab as a field-less stub that
    /// loads in the editor and kills the player build.</para>
    /// </summary>
    public class PadRelay : MonoBehaviour
    {
        public InventoryStation owner;
        void OnTriggerEnter(Collider other) { if (owner != null) owner.HandlePadEnter(other); }
        void OnTriggerStay(Collider other) { if (owner != null) owner.HandlePadStay(other); }
        void OnTriggerExit(Collider other) { if (owner != null) owner.HandlePadExit(other); }
    }
}
