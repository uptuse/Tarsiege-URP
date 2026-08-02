// A fixture content definition: one ScriptableObject subclass, so A2-005 has a real
// class to discover and a real GUID to resolve instances through.
using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Tarsiege/Fixture/DemoWeapon")]
    public class DemoWeaponDef : ScriptableObject
    {
        public float muzzleSpeed = 90f;
        public float damage = 40f;
    }
}
