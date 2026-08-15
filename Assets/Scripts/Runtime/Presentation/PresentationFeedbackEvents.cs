using System;
using UnityEngine;

namespace Tarsiege
{
    public static class PresentationFeedbackEvents
    {
        public static Action<float> SkiFlowKick;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => SkiFlowKick = null;
    }
}
