using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Remembers which prefab a pooled instance came from, so <see cref="ObjectPool"/>
    /// can return it to the right stack.
    ///
    /// <para>Top-level and in its own file on purpose: Unity binds one MonoScript per
    /// file by filename, and a nested MonoBehaviour never gets one at all. Without a
    /// MonoScript this serializes into a scene or prefab as a field-less stub that
    /// loads in the editor and kills the player build. Stays assembly-internal — the
    /// pool is the only legitimate reader.</para>
    /// </summary>
    sealed class PooledTag : MonoBehaviour
    {
        public GameObject sourcePrefab;
    }
}
