using UnityEngine;

namespace Tarsiege
{
    public enum PackKind
    {
        Passive,
        ActiveToggle,
        Deployable
    }

    public enum PassiveEffect
    {
        None,
        EnergyBoost,
        Shield,
        AmmoBoost
    }

    /// <summary>
    /// Data for all packs: passive (energy/shield/ammo), active toggles
    /// (repair/jammer/cloak), and deployables (inv station, turret, sensors, satchel).
    /// param1/param2 are effect-specific (e.g. regen mult 1.35 / cap bonus 15).
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Rig Definition")]
    public class PackDefinition : ScriptableObject
    {
        public string displayName = "Rig";
        [Tooltip("Resources asset name, e.g. 'EnergyPack'. Also keys behaviours (Repair/Cloak/Jammer/Satchel).")]
        public string packId = "";
        public PackKind kind = PackKind.Passive;

        [Tooltip("Energy drain per second while an ActiveToggle pack is on.")]
        public float energyDrainPerSecond = 0f;

        [Header("Deployable")]
        public string deployPrefabName = "";
        public int maxDeployed = 1;

        [Header("Passive")]
        public PassiveEffect passiveEffect = PassiveEffect.None;
        [Tooltip("Effect-specific (e.g. regen multiplier 1.35, heal rate, cap multiplier).")]
        public float param1 = 0f;
        [Tooltip("Effect-specific (e.g. energy capacity bonus 15, jammer radius).")]
        public float param2 = 0f;
    }
}
