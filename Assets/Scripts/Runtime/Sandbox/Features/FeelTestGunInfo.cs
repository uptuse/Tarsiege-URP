using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Descriptor GunGauntletForge bakes onto each feel-test gun prefab so
    /// GunFeelTestDirector can drive it without re-deriving anything: which animator
    /// states exist (P-key cycling), which one is the shot flourish (Fired trigger),
    /// and what to print on the HUD.
    /// </summary>
    public class FeelTestGunInfo : MonoBehaviour
    {
        public const string FireTrigger = "Fire";

        public string slug;
        public string displayName;
        public string[] animStates;
        public string defaultState;
        public string fireState;

        public bool HasFire => !string.IsNullOrEmpty(fireState);
    }
}
