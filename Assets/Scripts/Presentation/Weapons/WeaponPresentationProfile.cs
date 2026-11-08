using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Let Gravity Wait/Presentation/Weapon Presentation Profile")]
    public sealed class WeaponPresentationProfile : ScriptableObject
    {
        public string weaponId;
        public string muzzleFx = "FX_MuzzleFlash";
        public string tracerFx = "FX_Tracer";
        public float cameraImpulse = 0.15f;
        public float viewmodelRecoil = 0.08f;
        public float nearMissRadius = 3f;
    }
}
