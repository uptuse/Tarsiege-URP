using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Everything a WeaponDefinition needs to fire one shot. Built by WeaponController
    /// (players) or by turret/vehicle code.
    /// </summary>
    public struct FireContext
    {
        public Vector3 origin;
        public Vector3 direction;
        public Vector3 shooterVelocity;
        public Team team;
        public GameObject owner;
        /// <summary>Locked homing target; may be null.</summary>
        public TargetableEntity lockTarget;
        /// <summary>Shooter's energy pool; may be null. Used by energy-scaled weapons and beams.</summary>
        public EnergyPool energyPool;
        /// <summary>Current spread in degrees (WeaponController owns bloom state).</summary>
        public float spreadDegrees;
    }
}
