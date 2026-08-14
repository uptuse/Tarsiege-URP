using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Tarsiege/Presentation/Art Direction Profile")]
    public sealed class ArtDirectionProfile : ScriptableObject
    {
        // THESE DEFAULTS ARE THE SHIPPED ATMOSPHERE, not placeholders.
        //
        // AestheticForge emits ArtDirection.asset from a bare CreateInstance<ArtDirectionProfile>(),
        // and Forge.CreateAsset CopySerialized's it over the existing asset — a wholesale field
        // overwrite. So every value here IS what the next ForgeAesthetics run writes to disk, and
        // anything tuned in the .asset instead of here is destroyed by the next forge of the
        // env-reforge chain. That already happened once: the asset carried 650/400/165/0.52 while
        // these constants still read 2400/850/260/0.14, one forge run away from deleting the
        // atmosphere pass. Tune HERE; the asset is output.
        //
        // TerrainLookTests.FogProfile_IsTheAuthoredRuntimeSourceOfTruth pins code == asset.
        public const float DefaultClearMeanFreePath = 650f;
        public const float DefaultStormMeanFreePath = 400f;
        public const float DefaultFogBaseHeight = 165f;
        public const float DefaultFogFalloff = 440f;
        public const float DefaultFogSkyStrength = 0.52f;
        public const float DefaultArmorAccentEmissive = 1.6f;
        public static readonly Color DefaultClearFog = new(0.72f, 0.80f, 0.94f);

        [Header("Faction accents")]
        [ColorUsage(true, true)] public Color alphaAccent = new(0.05f, 4.5f, 6f);
        [ColorUsage(true, true)] public Color betaAccent = new(6f, 1.4f, 0.08f);
        public float architecturalEmissiveNits = 18000f;
        public float screenEmissiveNits = 12000f;
        [Range(0f, 1f)] public float emissiveExposureWeight = 1f;

        [Tooltip("Peak linear emissive of the ARMOUR accent, against a bloom threshold of 1.2 " +
                 "(UrpSetup.CreateVolumeProfile). This exists because the armour accent could " +
                 "not bloom at all: the authored HDR accents peak at 6.0, but the chain " +
                 "NormalizeHdrColor (/6) -> x0.42 -> x0.68 -> x1.35 threw the HDR magnitude away " +
                 "and landed at 0.33, so the one channel that reads at distance never haloed. " +
                 "The nozzle glows were unaffected — they multiply by 3.5-16.5 and always " +
                 "crossed — which is why this went unnoticed. Hue still comes from the muted " +
                 "display accent; this sets magnitude only. Raise for silhouette readability, " +
                 "lower toward 0.33 for the original look.")]
        [Min(0f)] public float armorAccentEmissive = DefaultArmorAccentEmissive;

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
        [Tooltip("How much of the team colour reaches the LARGE jetpack armour faces, versus " +
                 "the midnight-navy field coating. This was a hardcoded 0.035 — a 3.5% lerp " +
                 "that left Alpha at (0.048,0.069,0.118) and Beta at (0.060,0.063,0.106): the " +
                 "two teams differed by 0.012 and both read as black. At 200 m a player is a " +
                 "7x3 pixel smudge, so the large faces are the ONLY channel with enough area " +
                 "to carry identity. Raise for readability, lower for the original art intent.")]
        [Range(0f, 1f)] public float teamPaintCoverage = 0.60f;
        [Range(0f, 1f)] public float fieldMaintainedWear = 0.32f;
        [Range(0f, 1f)] public float fieldMaintainedDirt = 0.26f;
        [Range(0f, 1f)] public float armorPaintRoughness = 0.58f;

        [Header("Physical material ranges")]
        public Vector2 paintedArmorMetallic = new(0f, 0.15f);
        public Vector2 paintedArmorSmoothness = new(0.30f, 0.55f);
        public Vector2 exposedMetalMetallic = new(0.75f, 1f);
        public Vector2 exposedMetalSmoothness = new(0.25f, 0.60f);

        [Header("Atmosphere")]
        public Color clearFog = DefaultClearFog;
        public Color stormFog = new(0.62f, 0.68f, 0.80f);
        [Min(100f)] public float clearMeanFreePath = DefaultClearMeanFreePath;
        [Min(100f)] public float stormMeanFreePath = DefaultStormMeanFreePath;

        // These three were consts inside SkyDirector, which made every atmosphere experiment
        // a code edit plus a domain reload. They belong here with the rest of the per-map art
        // direction: this asset already owns fog colour and both mean free paths, so the whole
        // atmospheric look is now one patchable record.
        [Tooltip("Metres below which fog sits at full density. Lower values pool haze in the " +
                 "valleys and let ridge tops stand clear of it.")]
        [Min(0f)] public float fogBaseHeight = DefaultFogBaseHeight;
        [Tooltip("Metres of falloff above fogBaseHeight before the fog thins out.")]
        [Min(1f)] public float fogFalloff = DefaultFogFalloff;
        [Tooltip("How far distant terrain is pulled toward the sky colour. Low values leave " +
                 "far hills sitting IN FRONT of the sky; high values let them dissolve into it, " +
                 "which is what reads as real aerial perspective.")]
        [Range(0f, 1f)] public float fogSkyStrength = DefaultFogSkyStrength;

        [Tooltip("Daytime tint multiplied onto the skybox cubemap. A cubemap skybox multiplies " +
                 "_Tint by unity_ColorSpaceDouble, so 0.5 grey is NEUTRAL — which is exactly " +
                 "what it was, and why the sky read as flat grey no matter what the fog did. " +
                 "Push blue above 0.5 and red below it for daylight sky. Note SkyDirector's " +
                 "daySkyTint field does NOT drive this: it writes _SkyTint, the PROCEDURAL " +
                 "skybox's property name, which Tarsiege/SkyboxBlend does not expose.")]
        [ColorUsage(false, false)] public Color daySkyCubeTint = new(0.40f, 0.50f, 0.68f);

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
