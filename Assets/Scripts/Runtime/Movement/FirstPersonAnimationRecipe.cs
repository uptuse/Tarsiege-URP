using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Reusable first-person motion recipe. Grip release is opt-in because imported
    /// Humanoid clips are not guaranteed to match a weapon's actual grip geometry.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/First Person/Animation Recipe")]
    public sealed class FirstPersonAnimationRecipe : ScriptableObject
    {
        [Header("Authored Humanoid contribution")]
        public bool useAuthoredPosition = true;
        public bool useAuthoredRotation;

        [Header("Idle and movement")]
        [Min(0f)] public float idleFrequency = 1.35f;
        [Min(0f)] public float movementFrequency = 7f;
        public Vector3 idlePositionAmplitude = new Vector3(.0012f, .00066f, 0f);
        public Vector3 movementPositionAmplitude = new Vector3(.006f, .0033f, 0f);
        public Vector3 idleRotationAmplitude = new Vector3(.18f, .12f, .2f);
        public Vector3 movementRotationAmplitude = new Vector3(1.1f, .7f, 1.25f);
        [Min(.01f)] public float fullMovementSpeed = 8f;

        [Header("Fire")]
        public Vector3 firePosition = new Vector3(0f, .006f, -.035f);
        public Vector3 fireEuler = new Vector3(-4.5f, 0f, 1.2f);
        [Min(.01f)] public float fireKickFrequency = 1.35f;
        [Range(0f, 1f)] public float fireTailReduction = .25f;

        [Header("Reload")]
        public Vector3 reloadPosition = new Vector3(-.045f, -.04f, -.025f);
        public Vector3 reloadEuler = new Vector3(7f, -12f, -10f);
        public bool releaseSupportHandDuringReload;
        public Vector2 reloadReleaseRange = new Vector2(.08f, .28f);
        public Vector2 reloadRegripRange = new Vector2(.72f, .94f);

        [Header("Equip and switch")]
        public Vector3 equipPosition = new Vector3(.025f, -.08f, -.06f);
        public Vector3 equipEuler = new Vector3(11f, -4f, -12f);
        public bool releaseSupportHandDuringEquip;
        public Vector2 equipRegripRange = new Vector2(.28f, .82f);
    }
}
