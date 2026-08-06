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

        // ------------------------------------------------ C5 milestone 5: the bound seam
        //
        // These four are the whole branch condition for "does this shot become simulation
        // state or a MonoBehaviour". They are ADDITIVE and default to zero/null, so every
        // existing FireContext builder — turret, vehicle, test harness — keeps the legacy
        // path by construction rather than by remembering to opt out.

        /// <summary>
        /// The shooter's durable entity id, or 0 in an unbound composition. Non-zero is
        /// the ONLY thing that selects the deterministic projectile path.
        /// </summary>
        public ulong shooterEntity;

        /// <summary>
        /// C5 milestone 6: the session's seeded RNG, or null in an unbound composition.
        /// Non-null together with a non-zero <see cref="shooterEntity"/> is the whole branch
        /// condition for deterministic weapon spread; either one missing keeps the legacy
        /// <c>UnityEngine.Random</c> path, by construction rather than by remembering.
        /// </summary>
        public Tarsiege.Simulation.IDeterministicRngStreams rng;

        /// <summary>
        /// The EXECUTING authoritative tick, read from <c>SimContext.Time.Tick</c> and
        /// never from the host's committed <c>CurrentTick</c>: <c>SimulationHost.Advance</c>
        /// commits its tick only after the whole pipeline succeeds, so during execution the
        /// committed value is the PREVIOUS tick. This is the value that becomes
        /// <c>ProjectileState.SpawnTick</c>, the lifecycle request's tick, and the base of
        /// the absolute <c>ExpiryTick</c>.
        /// </summary>
        public ulong simTick;

        /// <summary>Authoritative tick rate, for the one seconds-to-ticks conversion at launch.</summary>
        public ushort tickRate;

        /// <summary>
        /// The shooter's projectile owner — the component that mints launch sequences and
        /// captures the live set (PROJECTILE_COLLECTION_CAPTURE.md §1, the per-shooter
        /// answer). Null in an unbound composition, and null for shooters that have no
        /// such owner (turrets, vehicles), which is why those keep the legacy path.
        /// </summary>
        public PackController projectileOwner;
    }
}
