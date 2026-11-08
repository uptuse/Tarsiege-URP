using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Single source of truth for HDRP physical light units → URP intensity multipliers.
    ///
    /// HDRP lit the scene in real units (directional in lux, punctual in lumen) and relied on an
    /// exposure stage to bring 100,000 lux daylight down to a viewable image. URP has neither
    /// physical units nor exposure: <c>Light.intensity</c> is a bare multiplier, and whatever the
    /// lights emit is what the tonemapper receives. Physical values therefore cannot be carried
    /// across — they must be renormalised against a reference.
    ///
    /// The reference chosen here is full daylight: <see cref="SunLux"/> maps to intensity 1.0,
    /// the URP convention for a sun. Everything else scales from that.
    ///
    /// CALIBRATION (see also <see cref="UrpExposure"/>): the divisors below are estimates.
    /// Derive them by forging a scene, shooting the base_wide / interior_hall / night_sky
    /// bookmarks, and matching against Screenshots/HDRP_Reference/. Every light in SceneForge and
    /// ArchitectureForge routes through here, so one edit re-tunes the whole scene coherently.
    /// </summary>
    public static class UrpLightUnits
    {
        /// <summary>
        /// HDRP lux representing full daylight, mapped to URP intensity 1.
        /// CALIBRATED: measured URP daylight at 1.18x HDRP across 7 bookmarks, so the
        /// divisor was raised 100000 -> 118000 to bring the sun down ~15%.
        /// 2026-09-02 lighting pass: lowered to 95000 (sun 0.85 -> 1.05) — the owner's
        /// playtest read the whole world as underexposed; terrain midtones were muddy
        /// even at midday elevation 46.
        /// </summary>
        public const float SunLux = 95000f;

        /// <summary>
        /// Scales physical candela (see <see cref="Punctual"/>) to URP intensity.
        ///
        /// This replaces the old flat <c>lumen / 340</c> divisor, which was wrong in kind, not
        /// just in magnitude: it spread every light's flux over a whole sphere, so a narrow spot
        /// was treated as being as dim as a bare bulb of the same wattage. HDRP divided by the
        /// cone's solid angle instead, which for the bunker hall's 70 degree spots is ~11x more
        /// intense. That single error is most of why interior_hall read 0.55x and why raising
        /// the lumen figures never moved it — the conversion, not the authored value, was the cap.
        ///
        /// The gain is set so that *point* lights keep the intensity the old divisor gave them
        /// (8000 lm -> 23.5), leaving spots to gain their proper concentration.
        /// CALIBRATED: raised 0.0370 -> 0.130 once ACES tonemapping was actually running. The
        /// 0.0370 value reproduced the old lumen/340 point-light brightness, but that had been
        /// tuned against an untonemapped image; with the tonemapper live, interior_hall measured
        /// 0.127x HDRP with 71% of pixels crushed to black.
        /// </summary>
        public const float PunctualCandelaPerUnit = 0.130f;

        /// <summary>
        /// Night lights are the one place a linear remap fails outright. HDRP ran the moon at
        /// 0.5 lux and opened the aperture to ~EV4; scaled linearly that is 0.000005 in URP —
        /// black. Night key lights are instead given an absolute floor and the mood is carried by
        /// UrpExposure's postExposure offset. NEEDS ART DIRECTION.
        /// </summary>
        public const float NightKeyMinimum = 0.09f;

        /// <summary>Directional light: HDRP lux → URP intensity.</summary>
        public static float Directional(float lux) => Mathf.Max(0f, lux / SunLux);

        /// <summary>
        /// Night-time directional (moon): linear remap would vanish, so the result is floored.
        /// </summary>
        public static float NightDirectional(float lux) =>
            Mathf.Max(NightKeyMinimum, Directional(lux));

        /// <summary>
        /// Point / spot light: HDRP lumen → URP intensity, via physical candela.
        ///
        /// URP's punctual attenuation is intensity / d², i.e. it treats intensity as candela, so
        /// the honest conversion is the same one Unity uses internally
        /// (<c>LightUnitUtils.LumenToCandela</c>): divide flux by the solid angle it is emitted
        /// into. Pass <paramref name="spotAngleDeg"/> for a spot; leave it at 0 for a point light.
        /// </summary>
        public static float Punctual(float lumen, float spotAngleDeg = 0f)
        {
            if (lumen <= 0f) return 0f;
            float solidAngle = spotAngleDeg > 0f
                ? 2f * Mathf.PI * (1f - Mathf.Cos(spotAngleDeg * Mathf.Deg2Rad * 0.5f))
                : 4f * Mathf.PI;
            // A degenerate cone would divide by ~0 and blow the light out.
            solidAngle = Mathf.Max(solidAngle, 0.01f);
            return lumen / solidAngle * PunctualCandelaPerUnit;
        }
    }
}
