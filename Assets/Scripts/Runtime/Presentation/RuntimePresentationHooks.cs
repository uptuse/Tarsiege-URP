using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Runtime-owned value/object seams implemented only by client Presentation.</summary>
    public static class RuntimePresentationHooks
    {
        public static Action<GameObject> SanitizeOfflineBot;
        public static Action<PlayerMotor, Vector3> GroundPoundImpulse;
        public static Action<VehicleSeat, PlayerAvatar, bool> VehicleSeatCamera;
        public static Action<PoweredObject, bool> PoweredObjectAudio;
        public static Action<BaseAlarmSystem, bool> BaseAlarmAudio;
        public static Action<float> CombatMusic;
        public static Action<WeaponController, WeaponDefinition> WeaponAudio;
        public static Action<WeaponController, WeaponDefinition> WeaponFireFeedback;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            SanitizeOfflineBot = null;
            GroundPoundImpulse = null;
            VehicleSeatCamera = null;
            PoweredObjectAudio = null;
            BaseAlarmAudio = null;
            CombatMusic = null;
            WeaponAudio = null;
            WeaponFireFeedback = null;
        }
    }
}
