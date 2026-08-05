using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Night vision goggles: owns the N toggle, the eased tube fade, and the gain the
    /// image-intensifier pass runs at (<see cref="TarsiegeNightVisionFeature"/>).
    ///
    /// Gain is analytic rather than histogram-metered: the tube amplifies by exactly the
    /// stops the sky has lost since noon, which is deterministic, costs nothing, and
    /// self-limits at midday into the washed-out green every NVG user knows — so "do not
    /// wear goggles in daylight" needs no rule behind it.
    ///
    /// Presentation only: free to use, always toggleable, never on the wire.
    /// </summary>
    public class NightVisionController : MonoBehaviour
    {
        [Tooltip("Seconds for the tube to fade fully in or out.")]
        public float toggleSeconds = 0.15f;
        [Tooltip("Gain multiplier on top of the recovered stops. Above 1 the tube slightly " +
                 "over-amplifies, which is what keeps deep shadow readable.")]
        public float gainScale = 1.6f;
        [Tooltip("Fallback gain when no SkyDirector is present to meter against.")]
        public float fallbackGain = 64f;
        [Tooltip("Photon-noise grain amplitude.")]
        [Range(0f, 0.5f)] public float noise = 0.12f;
        [Tooltip("Scanline modulation depth.")]
        [Range(0f, 0.5f)] public float scanline = 0.05f;
        [Tooltip("Circular tube-mask strength.")]
        [Range(0f, 1f)] public float mask = 0.35f;
        [Tooltip("Sun elevation below which the one-time 'press N' hint is offered.")]
        public float hintSunElevationDeg = -8f;

        /// <summary>
        /// Goggle state is a session preference, not a per-life one: it survives respawns
        /// (which destroy the avatar this component subscribes to) exactly as the camera-mode
        /// preference does.
        /// </summary>
        static bool s_on;
        static bool s_everUsed;
        static bool s_hintShown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_on = false;
            s_everUsed = false;
            s_hintShown = false;
        }

        PlayerAvatar _boundAvatar;
        PlayerInputRelay _boundRelay;
        float _intensity;

        void OnDisable() => Unsubscribe();

        void OnDestroy() => Unsubscribe();

        void Update()
        {
            // The relay lives on the avatar, which respawns; rebind whenever it changes
            // rather than assuming a subscription taken at Start is still live.
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            // The relay field is populated after the avatar registers, so a first bind can
            // legitimately miss and must be retried rather than latched.
            if (!ReferenceEquals(avatar, _boundAvatar) || (avatar != null && _boundRelay == null))
                Rebind(avatar);

            SkyDirector sky = SkyDirector.Instance;

            float target = s_on ? 1f : 0f;
            _intensity = Mathf.MoveTowards(_intensity, target,
                Time.unscaledDeltaTime / Mathf.Max(0.01f, toggleSeconds));

            float gain = fallbackGain;
            if (sky != null)
            {
                float stops = Mathf.Max(0f, sky.dayExposureEV - sky.CurrentExposureEV);
                gain = Mathf.Pow(2f, stops) * gainScale;
            }

            TarsiegeNightVisionFeature.DriveAll(
                Mathf.SmoothStep(0f, 1f, _intensity), gain, noise, scanline, mask);

            MaybeShowHint(sky);
        }

        void Rebind(PlayerAvatar avatar)
        {
            Unsubscribe();
            _boundAvatar = avatar;
            if (avatar == null || avatar.relay == null) return;
            _boundRelay = avatar.relay;
            _boundRelay.NightVisionToggled += Toggle;
            // Goggle state outlives the avatar, so re-assert the tag rather than letting a
            // respawn leave the HUD disagreeing with the tube.
            PushHud();
        }

        void Unsubscribe()
        {
            if (_boundRelay != null) _boundRelay.NightVisionToggled -= Toggle;
            _boundRelay = null;
            _boundAvatar = null;
        }

        void Toggle()
        {
            s_on = !s_on;
            s_everUsed = true;
            if (s_on) UiSfx.Confirm(); else UiSfx.Click();
            PushHud();
        }

        static void PushHud()
        {
            UIRouter router = UIRouter.Instance;
            if (router != null && router.Hud != null) router.Hud.SetNightVision(s_on);
        }

        /// <summary>
        /// One hint, once per session, and only while it is dark enough for the goggles to be
        /// the answer to what the player is looking at.
        /// </summary>
        void MaybeShowHint(SkyDirector sky)
        {
            if (s_hintShown || s_everUsed || sky == null) return;
            if (sky.CurrentSunElevationDeg >= hintSunElevationDeg) return;
            UIRouter router = UIRouter.Instance;
            if (router == null || router.Hud == null) return;
            router.Hud.ShowToast("Night vision — press N", new Color(0.42f, 0.95f, 0.52f, 1f));
            s_hintShown = true;
        }
    }
}
