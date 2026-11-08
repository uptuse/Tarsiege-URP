using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Let Gravity Wait/Frame Definition")]
    public class ArmorDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string displayName = "Medium — Roamer";

        [Header("Body")]
        public float mass = 100f;
        public float maxHealth = 150f;
        public float capsuleRadius = 0.45f;
        public float capsuleHeight = 2.0f;
        public float eyeHeight = 1.8f;
        public float stepOffset = 0.45f;

        [Header("Energy")]
        public float energyCapacity = 90f;
        public float energyRegen = 18f;

        [Header("Jetpack")]
        public float jetThrust = 40f;          // Firewolf JetAccel, m/s² world-up
        public float jetEnergyDrain = 25f;     // Firewolf unified fuel cost, u/s
        public float jetDirectionalFactor = 0.28f;

        [Header("Dive")]
        [Tooltip("Legacy serialized value. Firewolf-style diving is aerodynamic and free.")]
        public float diveEnergyDrain = 0f;

        [Header("Ground movement")]
        public float runSpeed = 14f;           // Firewolf WalkSpeed, m/s
        public float groundAccel = 120f;       // Firewolf ground force * traction
        public float groundFriction = 8f;      // 1/s exponential
        public float airAccel = 31.5f;         // Firewolf 14 * 2.25 air control
        public float skiFriction = 0.012f;     // μ

        [Header("Limits")]
        public float absoluteSpeedCap = 110f;  // m/s soft cap
        public float landingSoftCap = 20f;     // m/s into ground before damage

        [Header("Loadout")]
        public int weaponSlots = 4;
        [Tooltip("Weapon asset names this armor may NOT carry.")]
        public string[] forbiddenWeapons = new string[0];

        public bool AllowsWeapon(string weaponName)
        {
            foreach (var w in forbiddenWeapons)
                if (w == weaponName) return false;
            return true;
        }
    }
}
