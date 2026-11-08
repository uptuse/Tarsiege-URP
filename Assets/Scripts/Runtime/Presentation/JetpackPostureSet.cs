using System;
using UnityEngine;

namespace Tarsiege
{
    public enum JetpackArmorTier
    {
        Light,
        Medium,
        Heavy
    }

    public enum JetpackPodSide
    {
        Left = -1,
        Right = 1
    }

    public enum JetpackPodFunction
    {
        BackAuthority,
        SkiRotor,
        InnerSkiRail
    }

    [CreateAssetMenu(menuName = "Let Gravity Wait/Presentation/Frame Flight Posture Set")]
    public sealed class JetpackPostureSet : ScriptableObject
    {
        public const int PostureCount = 5;
        public const int LightPodCount = 4;
        public const int MediumPodCount = 4;
        public const int HeavyPodCount = 2;
        [Obsolete("Use GetPodCount(tier); retained for Medium compatibility.")]
        public const int PodCount = MediumPodCount;

        [Serializable]
        public struct PodRole
        {
            public string id;
            public JetpackPodSide side;
            [Range(0, 2)] public int layer;
            public JetpackPodFunction function;
            [Min(0f)] public float deploymentDelay;
        }

        [Serializable]
        public struct PolePose
        {
            public Quaternion restRotation;
            public Vector3 socketOffset;
            [Min(0.1f)] public float springFrequency;
            [Range(0f, 2f)] public float springZeta;
            [Range(0f, 1f)] public float authorityScale;
        }

        [Serializable]
        public struct Posture
        {
            public JetpackPosture posture;
            public PolePose[] pods;
        }

        [Serializable]
        public struct TierSet
        {
            public JetpackArmorTier tier;
            public PodRole[] roles;
            public Posture[] postures;
        }

        [SerializeField] TierSet[] tiers = new TierSet[3];

        public int Count => tiers != null ? tiers.Length : 0;

        public void Configure(TierSet[] values)
        {
            tiers = values;
        }

        public void Configure(Posture[] mediumPostures)
        {
            tiers = new[]
            {
                new TierSet
                {
                    tier = JetpackArmorTier.Medium,
                    roles = new[]
                    {
                        CompatibilityRole("UL", JetpackPodSide.Left, 0,
                            JetpackPodFunction.BackAuthority),
                        CompatibilityRole("UR", JetpackPodSide.Right, 0,
                            JetpackPodFunction.BackAuthority),
                        CompatibilityRole("LL", JetpackPodSide.Left, 1,
                            JetpackPodFunction.SkiRotor),
                        CompatibilityRole("LR", JetpackPodSide.Right, 1,
                            JetpackPodFunction.SkiRotor),
                    },
                    postures = mediumPostures,
                },
            };
        }

        public int GetPodCount(JetpackArmorTier tier)
        {
            return TryGetTier(tier, out TierSet value) && value.roles != null
                ? value.roles.Length
                : 0;
        }

        public bool TryGetTier(JetpackArmorTier tier, out TierSet value)
        {
            if (tiers != null)
            {
                for (int i = 0; i < tiers.Length; i++)
                {
                    if (tiers[i].tier != tier) continue;
                    value = tiers[i];
                    return Validate(value);
                }
            }

            value = default;
            return false;
        }

        public bool TryGetPosture(
            JetpackArmorTier tier,
            JetpackPosture posture,
            out Posture value)
        {
            if (TryGetTier(tier, out TierSet tierSet) && tierSet.postures != null)
            {
                for (int i = 0; i < tierSet.postures.Length; i++)
                {
                    if (tierSet.postures[i].posture != posture) continue;
                    value = tierSet.postures[i];
                    return value.pods != null &&
                           value.pods.Length == tierSet.roles.Length;
                }
            }

            value = default;
            return false;
        }

        public bool TryGetPosture(JetpackPosture posture, out Posture value)
        {
            return TryGetPosture(JetpackArmorTier.Medium, posture, out value);
        }

        public PolePose GetPose(
            JetpackArmorTier tier,
            JetpackPosture posture,
            int podIndex)
        {
            if (!TryGetPosture(tier, posture, out Posture value))
                throw new InvalidOperationException(
                    "Jetpack posture is missing or malformed: " + tier + "/" + posture);
            if (podIndex < 0 || podIndex >= value.pods.Length)
                throw new ArgumentOutOfRangeException(nameof(podIndex));
            return value.pods[podIndex];
        }

        public PolePose GetPose(JetpackPosture posture, int podIndex)
        {
            return GetPose(JetpackArmorTier.Medium, posture, podIndex);
        }

        public PodRole GetRole(JetpackArmorTier tier, int podIndex)
        {
            if (!TryGetTier(tier, out TierSet value))
                throw new InvalidOperationException(
                    "Jetpack tier is missing or malformed: " + tier);
            if (podIndex < 0 || podIndex >= value.roles.Length)
                throw new ArgumentOutOfRangeException(nameof(podIndex));
            return value.roles[podIndex];
        }

        static bool Validate(TierSet value)
        {
            int expected = value.tier == JetpackArmorTier.Light
                ? LightPodCount
                : value.tier == JetpackArmorTier.Heavy
                    ? HeavyPodCount
                    : MediumPodCount;
            if (value.roles == null || value.roles.Length != expected ||
                value.postures == null || value.postures.Length != PostureCount)
                return false;

            for (int i = 0; i < value.postures.Length; i++)
                if (value.postures[i].pods == null ||
                    value.postures[i].pods.Length != expected)
                    return false;
            return true;
        }

        static PodRole CompatibilityRole(
            string id,
            JetpackPodSide side,
            int layer,
            JetpackPodFunction function)
        {
            return new PodRole
            {
                id = id,
                side = side,
                layer = layer,
                function = function,
            };
        }
    }
}
