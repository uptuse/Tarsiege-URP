using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Presentation-only distance cull for a non-local avatar's third-person body.
    ///
    /// The 2026-08 jetpack/weapon art passes made each avatar body ~170 renderers and
    /// ~1.2M vertices with no LOD coverage beyond the armor skin, so ten offline bots
    /// cost ~18 ms/frame (measured 2026-09-02, the sandbox fps collapse). A body
    /// smaller than a few pixels cannot justify that, so beyond <see cref="cullAt"/>
    /// this disables the body's renderers, and re-enables exactly the set it disabled
    /// once the avatar comes back inside <see cref="showAt"/> (asymmetric thresholds so
    /// the boundary cannot flicker). Renderer.enabled, never SetActive: animators, IK
    /// and cosmetic controllers keep running, so nothing rebinds or snaps on return.
    ///
    /// Cosmetic visibility toggles (the spinfusor's cradle disc) can change while
    /// culled; the recorded set restores the state at cull time and the owning
    /// controller re-asserts its own state on its next toggle. At 500+ m that
    /// window is invisible.
    /// </summary>
    public sealed class DistantAvatarBodyCuller : MonoBehaviour
    {
        [Tooltip("Body renderers turn off beyond this camera distance (m).")]
        public float cullAt = 600f;
        [Tooltip("Body renderers come back inside this camera distance (m).")]
        public float showAt = 540f;

        Renderer[] _all = System.Array.Empty<Renderer>();
        Renderer[] _restore = System.Array.Empty<Renderer>();
        bool _culled;
        int _phase;

        public void Bind(GameObject body)
        {
            _all = body != null
                ? body.GetComponentsInChildren<Renderer>(true)
                : System.Array.Empty<Renderer>();
            _phase = _nextPhase++ % CheckInterval;
        }

        const int CheckInterval = 10; // frames between distance checks, staggered per bot
        static int _nextPhase;        // presentation-only stagger; no sim state

        void LateUpdate()
        {
            if (_all.Length == 0) return;
            if (Time.frameCount % CheckInterval != _phase) return;
            Camera cam = Camera.main;
            if (cam == null) return;

            float d2 = (cam.transform.position - transform.position).sqrMagnitude;
            if (!_culled && d2 > cullAt * cullAt)
            {
                int n = 0;
                for (int i = 0; i < _all.Length; i++)
                    if (_all[i] != null && _all[i].enabled) n++;
                var visible = new Renderer[n];
                n = 0;
                for (int i = 0; i < _all.Length; i++)
                {
                    if (_all[i] == null || !_all[i].enabled) continue;
                    visible[n++] = _all[i];
                    _all[i].enabled = false;
                }
                _restore = visible;
                _culled = true;
            }
            else if (_culled && d2 < showAt * showAt)
            {
                for (int i = 0; i < _restore.Length; i++)
                    if (_restore[i] != null) _restore[i].enabled = true;
                _restore = System.Array.Empty<Renderer>();
                _culled = false;
            }
        }
    }
}
