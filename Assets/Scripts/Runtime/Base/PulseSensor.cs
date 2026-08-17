using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// A sensor node feeding SensorNetwork. Base sensors carry Health + PoweredObject;
    /// deployed sensor packs may omit either (both optional).
    ///
    /// <para><b>Why this component gets NO authority stand-down when the mine, the turret
    /// trigger and the inventory pad all got one.</b> Those three MUTATE — they decide a
    /// blast, a shot, a heal — so running them on four peers ran the same gameplay four
    /// times. A pulse sensor mutates nothing at all. It registers itself in
    /// <c>RegistryOf&lt;PulseSensor&gt;</c> and answers <c>SensorNetwork.Detects</c>, a pure
    /// query, and both of its consumers are already correct per peer: bot target filtering
    /// runs on the server, and the command map is the local client's own HUD. Gating it
    /// would delete a client's radar without making the server any more authoritative.
    ///
    /// So Dep_PulseSensor (7016) and Dep_MotionSensor (7017) are registered on the strength
    /// of the query being LOCAL BY DESIGN — and the honest asterisk is that "local" means a
    /// client's answer is computed from its own copy of this sensor's health and power,
    /// neither of which replicates. A client can therefore still be shown contacts from a
    /// mast the server has already destroyed. That is the same scene-object state gap the
    /// generator cascade has, not a new one, and it is a v14 prerequisite.</para>
    /// </summary>
    public class PulseSensor : MonoBehaviour
    {
        [SimField(SimFieldClass.SimConfig)] public float radius = 300f;
        [SimField(SimFieldClass.SimConfig)] public Team team = Team.Alpha;
        [Tooltip("Motion sensor: only detects movers above the threshold, but sees cloaked ones.")]
        [SimField(SimFieldClass.SimConfig)] public bool motionOnly = false;
        [SimField(SimFieldClass.SimConfig)] public float motionThreshold = 4f;
        // The dish and its spin rate decide only what the mast LOOKS like doing. A peer whose
        // dish sat still would detect the same contacts at the same range on the same tick,
        // so neither belongs in the canonical digest — the same argument
        // Projectile.explosionFxName carries, made with the classification rather than with
        // an entry in the canonicalizer's exclusion set.
        [Tooltip("Optional rotating dish child.")]
        [SimField(SimFieldClass.Presentation)] public Transform dish;
        [SimField(SimFieldClass.Presentation)] public float dishSpinSpeed = 30f; // deg/s

        [SimField(SimFieldClass.DerivedCache)] Health _health;
        [SimField(SimFieldClass.DerivedCache)] PoweredObject _powered;

        public bool IsOperational =>
            (_health == null || _health.IsAlive) &&
            (_powered == null || _powered.IsPowered);

        void Awake()
        {
            _health = GetComponent<Health>();
            _powered = GetComponent<PoweredObject>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;
        }

        void OnEnable() => RegistryOf<PulseSensor>.Register(this);
        void OnDisable() => RegistryOf<PulseSensor>.Unregister(this);

        void Update()
        {
            if (dish != null && IsOperational)
                dish.Rotate(0f, dishSpinSpeed * Time.deltaTime, 0f, Space.Self);
        }
    }
}
