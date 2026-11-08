using System;
using UnityEngine;

namespace Tarsiege
{
    public enum WakeMovementState
    {
        Idle,
        Coast,
        Dive,
        Drift,
        Fly
    }

    public enum WakeQualityTier
    {
        Culled,
        Far,
        Mid,
        Near,
        Hero
    }

    [Serializable]
    public struct WakeStateStyle
    {
        public WakeMovementState state;
        [Min(0f)] public float envelopeWidth;
        [Min(0f)] public float coreWidth;
        [Min(0f)] public float turbulence;
        [Min(0.1f)] public float lifetime;
        [Range(0f, 2f)] public float heat;
    }

    [Serializable]
    public struct WakeQualitySettings
    {
        public WakeQualityTier tier;
        [Min(0f)] public float maxDistance;
        [Range(2, 8)] public int subdivisions;
        [Min(1f)] public float meshHz;
        [Min(1f)] public float pointDistanceScale;
        [Min(1f)] public float intervalScale;
        [Range(0.1f, 1f)] public float lifetimeScale;
        [Range(0f, 1f)] public float braidScale;
        [Range(0.1f, 1f)] public float widthScale;
        [Range(0, 4)] public int lightMediumStrands;
        [Range(0, 2)] public int heavyStrands;
        public bool surfaceResponse;
        public bool particles;
        public bool distortion;
    }

    [Serializable]
    public struct WakeClassStyle
    {
        public JetpackArmorTier tier;
        [Range(1, 4)] public int physicalWingCount;
        [Range(0.4f, 1.8f)] public float elasticity;
        [Range(0.4f, 1.8f)] public float persistence;
        [Range(0.4f, 1.8f)] public float compression;
        [Range(0.4f, 1.8f)] public float eventPulse;
    }

    /// <summary>
    /// Presentation-only movement truth recorded into each Wake point. Keeping the
    /// expression on the point means the atmospheric memory preserves what the Rider
    /// was doing when that section was written instead of repainting the entire trail
    /// from the Rider's current state.
    /// </summary>
    [Serializable]
    public struct WakeExpression
    {
        [Range(-1f, 1f)] public float signedTurn;
        [Range(0f, 1f)] public float braking;
        [Range(0f, 1f)] public float launch;
        [Range(0f, 1f)] public float energy;
        [Range(0f, 1f)] public float damage;
        [Range(0f, 1f)] public float interference;

        public static WakeExpression Healthy => new WakeExpression
        {
            energy = 1f
        };

        public static WakeExpression Lerp(
            in WakeExpression from, in WakeExpression to, float t)
        {
            return new WakeExpression
            {
                signedTurn = Mathf.Lerp(from.signedTurn, to.signedTurn, t),
                braking = Mathf.Lerp(from.braking, to.braking, t),
                launch = Mathf.Lerp(from.launch, to.launch, t),
                energy = Mathf.Lerp(from.energy, to.energy, t),
                damage = Mathf.Lerp(from.damage, to.damage, t),
                interference = Mathf.Lerp(
                    from.interference, to.interference, t)
            };
        }
    }

    /// <summary>
    /// Forge-owned presentation policy for the Rider Wake. This record contains only
    /// visual thresholds and quality choices; it never changes movement or replication.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Presentation/Wake Profile")]
    public sealed class WakePresentationProfile : ScriptableObject
    {
        [Header("Emission")]
        [Min(0f)] public float movementStartSpeed = 7.5f;
        [Min(0f)] public float coastStartSpeed = 12f;
        [Min(0f)] public float stopSpeed = 6f;

        [Header("Continuity")]
        [Min(0.5f)] public float discontinuityDistance = 12f;
        [Min(1f)] public float discontinuityVelocityAllowance = 2.5f;

        [Header("Importance LOD")]
        [Min(1f)] public float nearDistance = 35f;
        [Min(1f)] public float midDistance = 90f;
        [Min(1f)] public float farDistance = 180f;

        [Header("Key carrier")]
        public Color keyCoreColor = new Color(0.82f, 0.74f, 1f, 1f);
        [Min(0f)] public float keyPulseHz = 2.2f;
        [Range(0f, 1f)] public float keyCoreBlend = 0.72f;

        [Header("Frame weight")]
        [Min(0.1f)] public float lightWidth = 0.88f;
        [Min(0.1f)] public float mediumWidth = 1f;
        [Min(0.1f)] public float heavyWidth = 1.18f;

        [Header("Frame movement character")]
        public WakeClassStyle[] classStyles =
        {
            ClassStyle(JetpackArmorTier.Light, 4, 1.28f, 0.86f, 0.72f, 1.08f),
            ClassStyle(JetpackArmorTier.Medium, 4, 1f, 1f, 1f, 1f),
            ClassStyle(JetpackArmorTier.Heavy, 2, 0.68f, 1.30f, 1.42f, 1.24f),
        };

        [Header("Movement expression")]
        [Min(0.1f)] public float fullTurnLoad = 18f;
        [Min(0.1f)] public float fullBrakingLoad = 14f;
        [Min(0.05f)] public float launchPulseDuration = 0.72f;
        [Range(0f, 1f)] public float lowEnergyThreshold = 0.30f;
        [Range(0f, 1f)] public float criticalHealthThreshold = 0.34f;
        [Min(0.1f)] public float interactionRadius = 1.35f;
        [Range(0f, 2f)] public float interactionStrength = 0.72f;
        [Range(0f, 1f)] public float lowPassSurfaceThreshold = 0.58f;

        [Header("Class palettes — Gale")]
        public Color galeLight = new Color32(0x4A, 0xF2, 0xB5, 0xFF);
        public Color galeMedium = new Color32(0x25, 0xD9, 0x82, 0xFF);
        public Color galeHeavy = new Color32(0x18, 0xB7, 0xB0, 0xFF);
        public Color galeLightAccent = new Color32(0xD6, 0xFF, 0xAC, 0xFF);
        public Color galeMediumAccent = new Color32(0xA8, 0xFF, 0xE1, 0xFF);
        public Color galeHeavyAccent = new Color32(0x78, 0xEF, 0xFF, 0xFF);

        [Header("Class palettes — Forge")]
        public Color forgeLight = new Color32(0xFF, 0x9A, 0x3C, 0xFF);
        public Color forgeMedium = new Color32(0xFF, 0x6B, 0x2C, 0xFF);
        public Color forgeHeavy = new Color32(0xE8, 0x47, 0x2E, 0xFF);
        public Color forgeLightAccent = new Color32(0xFF, 0xE1, 0xA3, 0xFF);
        public Color forgeMediumAccent = new Color32(0xFF, 0xC0, 0xA0, 0xFF);
        public Color forgeHeavyAccent = new Color32(0xFF, 0x7C, 0x8E, 0xFF);

        [Header("Neutral and universal particles")]
        public Color neutralWake = new Color32(0xD7, 0xE1, 0xEE, 0xFF);
        public Color neutralWakeAccent = new Color32(0xBC, 0xA8, 0xFF, 0xFF);
        public Color particleSmoke = new Color32(0x7B, 0x83, 0x91, 0xFF);
        public Color particleHeat = new Color32(0xE8, 0xE2, 0xFF, 0xFF);
        public Color particleSurfaceWash = new Color32(0xB8, 0xD8, 0xE8, 0xFF);

        [Header("State styles")]
        public WakeStateStyle[] stateStyles =
        {
            Style(WakeMovementState.Idle, 0f, 0f, 0f, 0.5f, 0f),
            Style(WakeMovementState.Coast, 1f, 1f, 0.34f, 0.92f, 0.62f),
            Style(WakeMovementState.Dive, 0.74f, 1.24f, 0.22f, 0.92f, 0.96f),
            Style(WakeMovementState.Drift, 1.18f, 0.94f, 0.30f, 0.90f, 0.68f),
            Style(WakeMovementState.Fly, 1.08f, 1.16f, 0.42f, 0.90f, 1f),
        };

        [Header("Quality tiers")]
        public WakeQualitySettings[] qualitySettings =
        {
            Quality(WakeQualityTier.Hero, 0f, 6, 60f, 1f, 1f, 1f, 0.75f, 1f, 4, 2, true, true, true),
            Quality(WakeQualityTier.Near, 35f, 5, 30f, 1.15f, 1.15f, 0.72f, 0.52f, 0.82f, 4, 2, true, true, true),
            Quality(WakeQualityTier.Mid, 90f, 3, 20f, 1.8f, 1.7f, 0.48f, 0.24f, 0.72f, 2, 2, false, true, false),
            Quality(WakeQualityTier.Far, 180f, 2, 10f, 3.2f, 2.8f, 0.28f, 0f, 0.62f, 1, 1, false, false, false),
            Quality(WakeQualityTier.Culled, 0f, 2, 1f, 4f, 4f, 0.2f, 0f, 0.5f, 0, 0, false, false, false),
        };

        public WakeMovementState ResolveState(bool dive, bool drift, bool fly)
        {
            if (drift) return WakeMovementState.Drift;
            if (fly) return WakeMovementState.Fly;
            if (dive) return WakeMovementState.Dive;
            return WakeMovementState.Coast;
        }

        public bool ResolveEmission(bool wasEmitting, float speed, WakeMovementState state)
        {
            if (!IsFiniteNonNegative(speed)) return false;
            float threshold = wasEmitting
                ? Mathf.Min(stopSpeed, movementStartSpeed)
                : state == WakeMovementState.Coast
                    ? Mathf.Max(coastStartSpeed, movementStartSpeed)
                    : movementStartSpeed;
            return speed >= Mathf.Max(0f, threshold);
        }

        public WakeQualityTier ResolveQuality(bool localRider, bool keyCarrier, float distance)
        {
            if (localRider || keyCarrier) return WakeQualityTier.Hero;
            if (!IsFiniteNonNegative(distance)) return WakeQualityTier.Culled;
            if (distance <= nearDistance) return WakeQualityTier.Near;
            if (distance <= midDistance) return WakeQualityTier.Mid;
            if (distance <= farDistance) return WakeQualityTier.Far;
            return WakeQualityTier.Culled;
        }

        public bool IsDiscontinuity(float actualDistance, float speed, float dt)
        {
            if (!IsFiniteNonNegative(actualDistance)) return true;
            float expected = Mathf.Max(0f, speed) * Mathf.Max(0f, dt) *
                Mathf.Max(1f, discontinuityVelocityAllowance);
            return actualDistance > Mathf.Max(discontinuityDistance, expected);
        }

        public WakeStateStyle GetStateStyle(WakeMovementState state)
        {
            if (stateStyles != null)
                for (int i = 0; i < stateStyles.Length; i++)
                    if (stateStyles[i].state == state) return stateStyles[i];
            return Style(state, 1f, 1f, 1f, 1f, 1f);
        }

        public WakeQualitySettings GetQuality(WakeQualityTier tier)
        {
            if (qualitySettings != null)
                for (int i = 0; i < qualitySettings.Length; i++)
                    if (qualitySettings[i].tier == tier) return qualitySettings[i];
            return Quality(tier, 0f, 2, 1f, 4f, 4f, 0.25f, 0f,
                0.5f, tier == WakeQualityTier.Culled ? 0 : 1,
                tier == WakeQualityTier.Culled ? 0 : 1,
                false, false, false);
        }

        public float WidthFor(JetpackArmorTier tier)
        {
            return tier == JetpackArmorTier.Light ? lightWidth :
                tier == JetpackArmorTier.Heavy ? heavyWidth : mediumWidth;
        }

        public WakeClassStyle GetClassStyle(JetpackArmorTier tier)
        {
            if (classStyles != null)
                for (int i = 0; i < classStyles.Length; i++)
                    if (classStyles[i].tier == tier) return classStyles[i];
            return ClassStyle(tier,
                tier == JetpackArmorTier.Heavy ? 2 : 4,
                1f, 1f, 1f, 1f);
        }

        public int StrandBudgetFor(
            JetpackArmorTier tier, WakeQualityTier quality, int available)
        {
            if (available <= 0 || quality == WakeQualityTier.Culled) return 0;
            WakeQualitySettings settings = GetQuality(quality);
            int configured = tier == JetpackArmorTier.Heavy
                ? settings.heavyStrands : settings.lightMediumStrands;
            if (configured <= 0 && quality != WakeQualityTier.Culled)
                configured = quality >= WakeQualityTier.Near
                    ? GetClassStyle(tier).physicalWingCount
                    : quality == WakeQualityTier.Mid ? 2 : 1;
            return Mathf.Clamp(configured, 0, available);
        }

        public Color ColorFor(Team team, JetpackArmorTier tier)
        {
            if (team == Team.Alpha)
                return tier == JetpackArmorTier.Light ? galeLight :
                    tier == JetpackArmorTier.Heavy ? galeHeavy : galeMedium;
            if (team == Team.Beta)
                return tier == JetpackArmorTier.Light ? forgeLight :
                    tier == JetpackArmorTier.Heavy ? forgeHeavy : forgeMedium;
            return neutralWake;
        }

        public Color AccentFor(Team team, JetpackArmorTier tier)
        {
            if (team == Team.Alpha)
                return tier == JetpackArmorTier.Light ? galeLightAccent :
                    tier == JetpackArmorTier.Heavy ? galeHeavyAccent :
                    galeMediumAccent;
            if (team == Team.Beta)
                return tier == JetpackArmorTier.Light ? forgeLightAccent :
                    tier == JetpackArmorTier.Heavy ? forgeHeavyAccent :
                    forgeMediumAccent;
            return neutralWakeAccent;
        }

        public float KeyPulse(float time)
        {
            return 0.5f + 0.5f * Mathf.Sin(time * keyPulseHz * Mathf.PI * 2f);
        }

        static WakeStateStyle Style(
            WakeMovementState state, float envelope, float core,
            float turbulence, float lifetime, float heat)
        {
            return new WakeStateStyle
            {
                state = state,
                envelopeWidth = envelope,
                coreWidth = core,
                turbulence = turbulence,
                lifetime = lifetime,
                heat = heat
            };
        }

        static WakeClassStyle ClassStyle(
            JetpackArmorTier tier, int wings, float elasticity,
            float persistence, float compression, float eventPulse)
        {
            return new WakeClassStyle
            {
                tier = tier,
                physicalWingCount = wings,
                elasticity = elasticity,
                persistence = persistence,
                compression = compression,
                eventPulse = eventPulse
            };
        }

        static WakeQualitySettings Quality(
            WakeQualityTier tier, float maxDistance, int subdivisions,
            float meshHz, float pointScale, float intervalScale, float lifetimeScale,
            float braidScale, float widthScale, int lightMediumStrands,
            int heavyStrands, bool surface, bool particles, bool distortion)
        {
            return new WakeQualitySettings
            {
                tier = tier,
                maxDistance = maxDistance,
                subdivisions = subdivisions,
                meshHz = Mathf.Max(1f, meshHz),
                pointDistanceScale = pointScale,
                intervalScale = intervalScale,
                lifetimeScale = lifetimeScale,
                braidScale = braidScale,
                widthScale = widthScale,
                lightMediumStrands = lightMediumStrands,
                heavyStrands = heavyStrands,
                surfaceResponse = surface,
                particles = particles,
                distortion = distortion
            };
        }

        static bool IsFiniteNonNegative(float value)
        {
            return value >= 0f && !float.IsInfinity(value) && !float.IsNaN(value);
        }
    }
}
