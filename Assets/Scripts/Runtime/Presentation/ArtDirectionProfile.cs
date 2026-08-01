using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Tarsiege/Presentation/Art Direction Profile")]
    public sealed class ArtDirectionProfile : ScriptableObject
    {
        [Header("Faction accents")]
        [ColorUsage(true, true)] public Color alphaAccent = new(0.05f, 4.5f, 6f);
        [ColorUsage(true, true)] public Color betaAccent = new(6f, 1.4f, 0.08f);
        public float architecturalEmissiveNits = 18000f;
        public float screenEmissiveNits = 12000f;
        [Range(0f, 1f)] public float emissiveExposureWeight = 1f;

        [Header("Character armor palette (sRGB)")]
        public Color alphaArmorPrimary = new(0.129f, 0.310f, 0.471f);   // #214F78
        public Color alphaArmorSecondary = new(0.659f, 0.702f, 0.714f); // #A8B3B6
        public Color alphaArmorMarking = new(0.784f, 0.843f, 0.847f);   // #C8D7D8
        public Color alphaArmorEmissive = new(0f, 0.710f, 1f);          // #00B5FF
        public Color betaArmorPrimary = new(0.478f, 0.157f, 0.133f);    // #7A2822
        public Color betaArmorSecondary = new(0.200f, 0.125f, 0.169f);  // #33202B
        public Color betaArmorMarking = new(0.725f, 0.533f, 0.388f);    // #B98863
        public Color betaArmorEmissive = new(1f, 0.361f, 0f);           // #FF5C00
        public Color neutralArmorPrimary = new(0.690f, 0.690f, 0.690f);
        public Color neutralArmorSecondary = new(0.420f, 0.440f, 0.450f);
        [Range(0f, 1f)] public float fieldMaintainedWear = 0.32f;
        [Range(0f, 1f)] public float fieldMaintainedDirt = 0.26f;
        [Range(0f, 1f)] public float armorPaintRoughness = 0.58f;

        [Header("Physical material ranges")]
        public Vector2 paintedArmorMetallic = new(0f, 0.15f);
        public Vector2 paintedArmorSmoothness = new(0.30f, 0.55f);
        public Vector2 exposedMetalMetallic = new(0.75f, 1f);
        public Vector2 exposedMetalSmoothness = new(0.25f, 0.60f);

        [Header("Atmosphere")]
        public Color clearFog = new(0.86f, 0.90f, 1f);
        public Color stormFog = new(0.62f, 0.68f, 0.80f);
        public float clearMeanFreePath = 720f;
        public float stormMeanFreePath = 300f;

        public Color TeamAccent(Team team) => team == Team.Beta ? betaAccent : alphaAccent;

        public Color ArmorPrimary(Team team) => team switch
        {
            Team.Alpha => alphaArmorPrimary,
            Team.Beta => betaArmorPrimary,
            _ => neutralArmorPrimary,
        };

        public Color ArmorSecondary(Team team) => team switch
        {
            Team.Alpha => alphaArmorSecondary,
            Team.Beta => betaArmorSecondary,
            _ => neutralArmorSecondary,
        };

        public Color ArmorEmissive(Team team) => team switch
        {
            Team.Alpha => alphaArmorEmissive,
            Team.Beta => betaArmorEmissive,
            _ => Color.white,
        };

        public Color ArmorMarking(Team team) => team switch
        {
            Team.Alpha => alphaArmorMarking,
            Team.Beta => betaArmorMarking,
            _ => new Color(0.72f, 0.74f, 0.74f),
        };
    }
}
