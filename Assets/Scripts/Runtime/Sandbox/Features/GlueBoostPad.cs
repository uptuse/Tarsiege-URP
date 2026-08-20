using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// A Mario-Kart boost strip for glue circuits. A thin emissive line laid across a
    /// ride surface; a GLUED rider crossing it gets one <see cref="PlayerMotor.ApplyGlueBoost"/>
    /// kick along their own velocity. Walkers and un-glued riders get nothing — the
    /// gate lives in the motor, not here, so the pad cannot become a general
    /// accelerator by accident.
    ///
    /// <para><b>Physics shape.</b> The trigger volume sits on the Ignore Raycast
    /// layer (2): it must be OUTSIDE every simulation query mask, because a collider
    /// on a sim layer that the registry cannot attribute is a fatal
    /// <c>SimWorldQueryException</c> — the exact latch the runtime-spawned gauntlet
    /// pieces caused. Triggers fire against the CharacterController regardless of
    /// layer masks (collision matrix, not query mask).</para>
    ///
    /// <para><b>Per-rider cooldown</b> rather than per-pad disable: two riders racing
    /// the same line must both get their kick, but one rider oscillating on the strip
    /// (a bowl lip is exactly where pads live) must not machine-gun it.</para>
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class GlueBoostPad : MonoBehaviour
    {
        public const float CooldownSeconds = 0.8f;

        /// <summary>Emissive pulse multiplier applied to the strip on a hit.</summary>
        const float PulseGain = 3.2f;
        const float PulseDecay = 4.5f;

        static readonly Dictionary<PlayerMotor, float> LastBoost =
            new Dictionary<PlayerMotor, float>();

        // Domain reload is disabled, so this per-motor cooldown table would leak
        // dead PlayerMotor keys (and stale Time.time stamps) from one play session
        // into the next (StaticResetTests).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => LastBoost.Clear();

        Renderer _strip;
        MaterialPropertyBlock _block;
        Color _baseEmissive = Color.clear;
        float _pulse;
        static readonly int EmissiveId = Shader.PropertyToID("_EmissionColor");

        void Awake()
        {
            var box = GetComponent<BoxCollider>();
            box.isTrigger = true;
            gameObject.layer = 2; // Ignore Raycast — outside every sim query mask
            _strip = GetComponentInChildren<Renderer>();
            if (_strip != null)
            {
                _block = new MaterialPropertyBlock();
                if (_strip.sharedMaterial != null &&
                    _strip.sharedMaterial.HasProperty(EmissiveId))
                    _baseEmissive = _strip.sharedMaterial.GetColor(EmissiveId);
            }
        }

        void OnTriggerEnter(Collider other)
        {
            var motor = other.GetComponentInParent<PlayerMotor>();
            if (motor == null || !motor.GlueActive) return;

            float last;
            if (LastBoost.TryGetValue(motor, out last) &&
                Time.time - last < CooldownSeconds) return;
            LastBoost[motor] = Time.time;

            motor.ApplyGlueBoost();
            _pulse = PulseGain;
        }

        void Update()
        {
            if (_strip == null || _pulse <= 0f) return;
            _pulse = Mathf.Max(0f, _pulse - PulseDecay * Time.deltaTime);
            _block.SetColor(EmissiveId, _baseEmissive * (1f + _pulse));
            _strip.SetPropertyBlock(_block);
        }
    }
}
