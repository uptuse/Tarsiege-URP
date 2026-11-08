using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>Creates the data contracts used by the AAA vertical-slice systems.</summary>
    internal static class AestheticForge
    {
        const string DataDir = "Assets/Resources/Data/Presentation/";

        internal static void Run()
        {
            Forge.CreateAsset(ScriptableObject.CreateInstance<ArtDirectionProfile>(),
                DataDir + "ArtDirection.asset");

            ForgeWakePresentation();


            CreateQuality("VisualQuality_Performance", VisualQualityTier.Performance,
                60f, 0.8f, 0f, 0f, 64, 1f, false);
            CreateQuality("VisualQuality_High", VisualQualityTier.High,
                90f, 1.15f, 120f, 0.35f, 112, 1f, true);
            CreateQuality("VisualQuality_Showcase", VisualQualityTier.Showcase,
                250f, 2f, 450f, 1f, 320, 1.25f, true);

            var responses = ScriptableObject.CreateInstance<SurfaceResponseProfile>();
            responses.effects = new[]
            {
                Effect(SurfaceKind.Default, "FX_Impact", "FX_Explosion_M", 75f),
                Effect(SurfaceKind.Soil, "FX_Impact_Soil", "FX_Explosion_M", 70f),
                Effect(SurfaceKind.Grass, "FX_Impact_Soil", "FX_Explosion_M", 70f),
                Effect(SurfaceKind.Rock, "FX_Impact_Rock", "FX_Explosion_M", 85f),
                Effect(SurfaceKind.Armor, "FX_Impact_Armor", "FX_Explosion_M", 85f),
                Effect(SurfaceKind.Shield, "FX_Impact_Shield", "FX_Explosion_M", 90f),
                Effect(SurfaceKind.Character, "FX_Impact_Armor", "FX_Explosion_M", 75f),
            };
            Forge.CreateAsset(responses, DataDir + "SurfaceResponses.asset");
            CreateEnvironmentAuthoring();

            CreateWeaponPresentation("Spinfusor", 0.32f, 0.14f, 5f);
            CreateWeaponPresentation("Chaingun", 0.08f, 0.04f, 2f);
            CreateWeaponPresentation("Plasma", 0.2f, 0.09f, 4f);
        }

        static void CreateEnvironmentAuthoring()
        {
            var profile = ScriptableObject.CreateInstance<EnvironmentAuthoringProfile>();
            profile.routes = new[]
            {
                Route("Valley Run", TraversalRouteKind.PrimarySkiLine, 22f,
                    new(900f, 1000f), new(1500f, 1740f), new(2380f, 2470f),
                    new(3200f, 3100f)),
                Route("Western Crown", TraversalRouteKind.HighRisk, 13f,
                    new(820f, 1120f), new(1230f, 1900f), new(1880f, 2780f),
                    new(2830f, 3260f)),
                Route("Eastern Defile", TraversalRouteKind.ShelteredCombat, 16f,
                    new(1030f, 1050f), new(1740f, 1510f), new(2580f, 2220f),
                    new(3270f, 3000f)),
            };
            profile.biomeZones = new[]
            {
                new BiomeZone {
                    name = "Alpha Trampled Perimeter", center = new(900f, 1000f),
                    radius = 250f, vegetationBias = -0.65f, exposedSoilBias = 0.55f,
                    macroTint = new Color(0.92f, 0.92f, 0.88f)
                },
                new BiomeZone {
                    name = "Central Meadow", center = new(2100f, 2200f),
                    radius = 620f, vegetationBias = 0.35f, exposedSoilBias = -0.2f,
                    macroTint = new Color(0.86f, 1f, 0.80f)
                }
            };
            Forge.CreateAsset(profile, DataDir + "EnvironmentAuthoring.asset");
        }

        static TraversalRoute Route(string name, TraversalRouteKind kind, float width,
            params Vector2[] points) => new()
        {
            name = name, kind = kind, visualWidth = width, worldPoints = points
        };

        static SurfaceEffectSet Effect(SurfaceKind surface, string light, string heavy,
            float threshold) => new()
        {
            surface = surface, lightFx = light, heavyFx = heavy,
            heavyEnergy = threshold, lifetime = 3f
        };

        static void CreateQuality(string name, VisualQualityTier tier, float shadows,
            float lod, float grass, float density, int fx, float scale, bool reflections)
        {
            string path = DataDir + name + ".asset";
            var previous = AssetDatabase.LoadAssetAtPath<VisualQualityProfile>(path);
            var p = ScriptableObject.CreateInstance<VisualQualityProfile>();
            p.name = name;
            // Iterative art passes may run after UrpSetup. Preserve the tier's
            // renderer/pipeline wiring instead of silently reverting to the
            // project-wide fallback pipeline.
            if (previous != null)
                p.pipelineAsset = previous.pipelineAsset;
            p.tier = tier;
            p.unityQualityLevel = tier == VisualQualityTier.Performance ? 2
                : tier == VisualQualityTier.High ? 3 : 5;
            p.targetFrameRate = 120;
            p.shadowDistance = shadows;
            p.shadowCascades = tier == VisualQualityTier.Performance ? 2 : 4;
            p.lodBias = lod;
            p.grassDistance = grass;
            p.detailDensity = density;
            p.maxPooledFx = fx;
            p.maxTransientLights = tier == VisualQualityTier.Showcase ? 48 : 24;
            p.maxPersistentDecals = tier == VisualQualityTier.Showcase ? 256 : 128;
            p.renderScale = scale;
            // Far clip must clear the terrain, not the play corridor. The map spans
            // 0..4096 and the sites sit ~1500 m from centre, so the far corner is up to
            // ~4400 m from a player: at the old High 3500 the terrain's OWN far edge was
            // being clipped, which reads in game as "the map ends" — the hard horizon
            // cutoff this change exists to fix. Performance was worse still at 2200.
            // Note SceneForge authors 6000 on the camera but VisualQualityProfile.Apply
            // stamps this value over every camera each time a profile applies, so this
            // is the number that actually ships.
            // Performance keeps the tightest clip that still clears the terrain.
            p.cameraFarClip = tier == VisualQualityTier.Performance ? 4600f : 6000f;
            p.highQualityReflections = reflections;
            p.volumetrics = tier != VisualQualityTier.Performance;
            // High gets clouds too, not just Showcase. High is the tier the game and
            // every screenshot bookmark actually run at, and Apply() pushes this straight
            // onto every volume profile as clouds.active — so Showcase-only meant the sky
            // was unconditionally cloudless everywhere it mattered, no matter how the
            // VolumetricClouds override was configured. Performance stays off by design.
            p.volumetricClouds = tier != VisualQualityTier.Performance;
            p.screenSpaceReflections = tier == VisualQualityTier.Showcase;
            p.screenSpaceGlobalIllumination = tier != VisualQualityTier.Performance;
            p.ambientOcclusion = tier != VisualQualityTier.Performance;
            p.contactShadows = tier != VisualQualityTier.Performance;
            Forge.CreateAsset(p, path);
        }

        static void CreateWeaponPresentation(string id, float impulse, float recoil,
            float nearMiss)
        {
            var p = ScriptableObject.CreateInstance<WeaponPresentationProfile>();
            p.weaponId = id;
            p.cameraImpulse = impulse;
            p.viewmodelRecoil = recoil;
            p.nearMissRadius = nearMiss;
            Forge.CreateAsset(p, DataDir + "WeaponPresentation_" + id + ".asset");
        }


        internal static void ForgeWakePresentation()
        {
            var profile = ScriptableObject.CreateInstance<WakePresentationProfile>();
            profile.name = "WakePresentation";
            Forge.CreateAsset(
                profile, DataDir + "WakePresentation.asset");
        }
    }
}
