using UnityEngine;

namespace Tarsiege
{
    public enum VehicleLocomotionMode
    {
        Flight,
        GroundSkimmer
    }

    /// <summary>
    /// Tuning data for one vehicle type (Shrike, Havoc). Created by AssetForge under
    /// Resources/Data/Vehicles/; loaded by vehicle stations and PrefabForge.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Vehicle Definition")]
    public class VehicleDefinition : ScriptableObject
    {
        public string displayName;
        public string vehicleId;
        public string prefabName;
        public VehicleLocomotionMode locomotionMode = VehicleLocomotionMode.Flight;

        public float maxHealth = 300f;
        public float mass = 900f;

        public float maxSpeed = 85f;
        public float boostMaxSpeed = 120f;
        public float thrustAccel = 35f;
        public float strafeFactor = 0.6f;
        public float vertUpAccel = 25f;
        public float vertDownAccel = 15f;

        public float boostAccel = 70f;
        public float boostEnergyPerSecond = 25f;

        public float energyCapacity = 100f;
        public float energyRegen = 20f;

        public float pitchYawSpeed = 120f;
        public float maxBank = 60f;

        public float hoverAssistFullHeight = 3f;
        public float hoverAssistFadeHeight = 6f;

        public int flares = 6;
        public float flareCooldown = 2f;

        public float crashDamageK = 0.04f;
        public float crashMinSpeed = 12f;

        public float explosionDamage = 120f;
        public float explosionRadius = 8f;
    }
}
