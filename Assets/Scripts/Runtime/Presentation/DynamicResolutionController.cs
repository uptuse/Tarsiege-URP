using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Frame-time driven render-scale controller.
    /// HDRP had a callback-based DRS handler that owned allocation and TAAU reconstruction;
    /// URP has no equivalent, so this drives <see cref="UniversalRenderPipelineAsset.renderScale"/>
    /// directly and URP's upscaling filter does the reconstruction. Same control law as the
    /// HDRP version — shed pixels fast, recover slowly — so pacing behaviour carries over.
    /// </summary>
    public sealed class DynamicResolutionController : MonoBehaviour
    {
        static float _minimum = 0.67f;
        static float _maximum = 1f;
        static float _current = 1f;
        static float _smoothedFrameMs = 8.33f;
        static float _targetFrameMs = 8.33f;
        static bool _enabled;

        /// <summary>
        /// Domain reload is disabled, so a session that ended mid-downscale starts the next
        /// one already downscaled — and with a smoothed frame time inherited from a
        /// different scene, which is what the smoothing exists to avoid reacting to.
        /// Restores the authored defaults rather than merely disabling.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _minimum = 0.67f;
            _maximum = 1f;
            _current = 1f;
            _smoothedFrameMs = 8.33f;
            _targetFrameMs = 8.33f;
            _enabled = false;
        }

        public static void Configure(float minimumScale, float maximumScale, int targetFps)
        {
            _minimum = Mathf.Clamp(minimumScale, 0.5f, 1f);
            _maximum = Mathf.Clamp(maximumScale, _minimum, 1f);
            _targetFrameMs = 1000f / Mathf.Max(30, targetFps);
            _current = Mathf.Clamp(_current, _minimum, _maximum);
            _enabled = _minimum < _maximum;
        }

        void Update()
        {
            if (!_enabled) return;
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
                return;

            float frameMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000f, 0.1f, 100f);
            _smoothedFrameMs = Mathf.Lerp(_smoothedFrameMs, frameMs, 0.08f);

            // Deliberately asymmetric: recover quality slowly to avoid resolution
            // pumping, shed pixels quickly when a GPU-heavy vista or effect arrives.
            if (_smoothedFrameMs > _targetFrameMs * 1.06f)
                _current -= 0.018f;
            else if (_smoothedFrameMs < _targetFrameMs * 0.90f)
                _current += 0.006f;

            _current = Mathf.Clamp(_current, _minimum, _maximum);

            // URP reallocates its render targets when renderScale changes, so only write on a
            // meaningful delta rather than every frame.
            if (Mathf.Abs(urp.renderScale - _current) > 0.005f)
                urp.renderScale = _current;
        }
    }
}
