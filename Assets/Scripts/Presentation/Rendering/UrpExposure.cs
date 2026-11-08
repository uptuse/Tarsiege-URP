using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Single source of truth for the HDRP-EV → URP-postExposure mapping.
    ///
    /// HDRP metered scenes in absolute EV100 and stopped the image down accordingly. URP has no
    /// exposure stage at all: brightness comes straight from light intensity, and the only knob is
    /// ColorAdjustments.postExposure, a relative offset in stops applied after tonemapping.
    ///
    /// So EV cannot be carried across literally. Instead EV is expressed as stops away from the
    /// daylight reference — <see cref="ReferenceEV"/> maps to 0 — and compressed, because the raw
    /// HDRP swing (13 EV day → 4 EV night) is 9 stops and would blow out a URP scene that was
    /// never stopped down to begin with.
    ///
    /// CALIBRATION: <see cref="Compression"/> is currently an estimate. Derive it by forging a
    /// scene, shooting the base_wide and night_sky bookmarks, and matching against
    /// Screenshots/HDRP_Reference/. Both the runtime day/night curve (SkyDirector) and every
    /// deterministic screenshot read this constant, so one edit re-tunes everything coherently.
    /// </summary>
    public static class UrpExposure
    {
        /// <summary>Daylight EV100 that maps to a zero postExposure offset.</summary>
        public const float ReferenceEV = 13f;

        /// <summary>
        /// Fraction of the HDRP EV swing applied as postExposure stops.
        /// CALIBRATED: 0.35 pushed night_sky to +3 stops on top of an already-bright scene
        /// (55% of pixels clipped). Darkness now comes from the skybox/ambient curve in
        /// SkyDirector, so postExposure only carries mood.
        /// </summary>
        public const float Compression = 0.10f;

        /// <summary>
        /// Flat postExposure offset in stops applied to every mapping.
        ///
        /// CALIBRATED: with the post stack finally running (the renderer had no PostProcessData,
        /// so ACES tonemapping and all grading were being skipped entirely), the tonemapper pulls
        /// the mids down and the whole set measured ~0.79x HDRP. Keep the daylight mapping neutral:
        /// day EV 12.3 contributes +0.07 here, so this bias cancels it. Weapon readability is handled
        /// by FirstPersonWeaponLighting, not by lifting the entire world into highlight compression.
        /// Every previous constant in this file and in UrpLightUnits was tuned against an
        /// untonemapped image, so they are all suspect until re-measured.
        ///
        /// 2026-09-02 lighting pass: -0.07 (HDRP-neutral) -> +0.18. Matching the HDRP
        /// reference exactly still read as underexposed to the owner in playtest; this is
        /// a deliberate quarter-stop lift above reference, applied world-wide.
        /// </summary>
        public const float Bias = 0.18f;

        /// <summary>HDRP EV100 → URP postExposure offset in stops.</summary>
        public static float ToPostExposure(float ev) =>
            (ReferenceEV - ev) * Compression + Bias;

        /// <summary>
        /// Pin a deterministic exposure on a profile, the URP analogue of setting HDRP's
        /// Exposure to Fixed. Adds ColorAdjustments if absent. Returns null if there is no profile.
        /// </summary>
        public static ColorAdjustments Pin(VolumeProfile profile, float ev)
        {
            if (profile == null) return null;
            if (!profile.TryGet(out ColorAdjustments color))
                color = profile.Add<ColorAdjustments>(true);
            color.active = true;
            color.postExposure.overrideState = true;
            color.postExposure.value = ToPostExposure(ev);
            return color;
        }

        /// <summary>Pin exposure on every loaded global Volume (screenshot determinism).</summary>
        public static void PinAll(float ev)
        {
            foreach (var volume in Object.FindObjectsByType<Volume>(
                         FindObjectsInactive.Include))
                Pin(volume.profile, ev);
        }
    }
}
