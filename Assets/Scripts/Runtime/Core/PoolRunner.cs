using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Coroutine host for <see cref="ObjectPool.ReturnAfter"/>. Lives in its own file
    /// because Unity binds one MonoScript per file by filename; a MonoBehaviour without
    /// one serializes into a scene or prefab as a field-less stub that loads in the
    /// editor and kills the player build.
    /// </summary>
    public class PoolRunner : MonoBehaviour
    {
        static PoolRunner _instance;

        /// <summary>
        /// The runner is <c>DontDestroyOnLoad</c>, so it outlives scene changes by design —
        /// but not a play session. With domain reload disabled the static reference would
        /// survive into the next session pointing at a destroyed GameObject, and every
        /// <see cref="ObjectPool.ReturnAfter"/> would then start a coroutine on a corpse.
        /// Nulling it makes the next access rebuild the runner, which is what the lazy
        /// getter is already written to do.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _instance = null;

        public static PoolRunner Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("~PoolRunner");
                    // DontDestroyOnLoad throws outside play mode; editor capture
                    // harnesses drive the FX path too, and their runner should be
                    // an ordinary transient object instead of a crash.
                    if (Application.isPlaying)
                        DontDestroyOnLoad(go);
                    else
                        go.hideFlags = HideFlags.HideAndDontSave;
                    _instance = go.AddComponent<PoolRunner>();
                }
                return _instance;
            }
        }

        public static System.Collections.IEnumerator ReturnLater(GameObject go, float seconds)
        {
            yield return new WaitForSeconds(seconds);
            ObjectPool.Return(go);
        }
    }
}
