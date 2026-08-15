using System;
using UnityEngine;

namespace Tarsiege
{
    public interface ISettingsPresentation
    {
        event Action Closed;
        void Open();
    }

    public static class SettingsPresentation
    {
        public static ISettingsPresentation Current { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Current = null;
    }
}
