using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Sensor-jamming field. Registered while active; SensorNetwork queries
    /// RegistryOf&lt;JammerField&gt; to suppress detection inside radius.
    /// </summary>
    public class JammerField : MonoBehaviour
    {
        [SimField(SimFieldClass.SimConfig)]
        public float radius = 40f;

        /// <summary>
        /// §C6 <b>SimConfig</b>: the wearer's team, re-derived rather than decided.
        ///
        /// <para>It is gameplay-affecting — <c>SensorNetwork</c> hides a target from ENEMY
        /// sensors when a jammer of the target's own team covers it — but this component
        /// never chooses the value. <c>PackController.EnsureJammerComponent</c> writes it
        /// from <c>PackController.MyTeam</c>, which reads the replicated
        /// <c>Health.team</c> live, on every step the jammer pack is active. So the field is
        /// a cache of an authoritative value that arrives through
        /// <c>HealthState.Team</c>, exactly like <c>TargetableEntity.team</c>, and it is
        /// neither captured nor restored.</para>
        ///
        /// <para>THE RE-DERIVATION IS WHY THIS CLASSIFICATION IS HONEST, and until this
        /// change it was not: the write sat inside <c>EnsureJammerComponent</c>'s
        /// create-once guard, so the very first activation pinned the team for the life of
        /// the avatar's jammer object. A player the authority moved to the other side kept
        /// jamming for the side they had left. The write now happens on every call, which
        /// makes "SimConfig, re-derived from Health" true by construction and needs no
        /// listener of its own.</para>
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        public Team team = Team.Alpha;

        void OnEnable() => RegistryOf<JammerField>.Register(this);
        void OnDisable() => RegistryOf<JammerField>.Unregister(this);
    }
}
