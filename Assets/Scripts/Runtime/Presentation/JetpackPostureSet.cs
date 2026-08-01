using System;
using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Tarsiege/Presentation/Jetpack Posture Set")]
    public sealed class JetpackPostureSet : ScriptableObject
    {
        public const int PostureCount = 5;
        public const int PodCount = 4;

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

        [SerializeField] Posture[] postures = new Posture[PostureCount];

        public int Count => postures != null ? postures.Length : 0;

        public void Configure(Posture[] values)
        {
            postures = values;
        }

        public bool TryGetPosture(JetpackPosture posture, out Posture value)
        {
            if (postures != null)
            {
                for (int i = 0; i < postures.Length; i++)
                {
                    if (postures[i].posture != posture) continue;
                    value = postures[i];
                    return value.pods != null && value.pods.Length == PodCount;
                }
            }

            value = default;
            return false;
        }

        public PolePose GetPose(JetpackPosture posture, int podIndex)
        {
            if (podIndex < 0 || podIndex >= PodCount)
                throw new ArgumentOutOfRangeException(nameof(podIndex));
            if (!TryGetPosture(posture, out Posture value))
                throw new InvalidOperationException(
                    "Jetpack posture is missing or malformed: " + posture);
            return value.pods[podIndex];
        }
    }
}
