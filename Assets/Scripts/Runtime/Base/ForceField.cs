using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Team-selective energy barrier. Friendly players/vehicles pass (per-collider
    /// Physics.IgnoreCollision against the solid plate); hostiles are pushed back out
    /// the side they entered from. transform.forward is the field normal. Powers down
    /// with the base (colliders + visual off).
    /// </summary>
    public class ForceField : MonoBehaviour
    {
        static readonly int EmissiveColorId = Shader.PropertyToID("_EmissionColor");

        public Team team = Team.Alpha;
        [Tooltip("Trigger volume detecting who touches the field (forge-wired; auto-found).")]
        public Collider triggerCollider;
        [Tooltip("Solid plate on the ForceField layer that blocks hostiles/projectiles (forge-wired; auto-found).")]
        public Collider solidCollider;
        [Tooltip("Outward speed enforced on hostiles inside the field.")]
        public float pushSpeed = 8f;
        public float pulseSpeed = 4f;

        Health _health;
        PoweredObject _powered;
        Renderer _renderer;
        MaterialPropertyBlock _mpb;
        Color _baseEmissive;
        bool _hasEmissive;
        bool _active = true;

        readonly Dictionary<Collider, float> _entrySide = new Dictionary<Collider, float>();

        void Awake()
        {
            _health = GetComponent<Health>();
            _powered = GetComponent<PoweredObject>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;

            if (triggerCollider == null || solidCollider == null)
            {
                foreach (var c in GetComponentsInChildren<Collider>(true))
                {
                    if (c.isTrigger) { if (triggerCollider == null) triggerCollider = c; }
                    else { if (solidCollider == null) solidCollider = c; }
                }
            }

            _renderer = GetComponentInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();
            var mat = _renderer != null ? _renderer.sharedMaterial : null;
            if (mat != null && mat.HasProperty(EmissiveColorId))
            {
                _hasEmissive = true;
                _baseEmissive = mat.GetColor(EmissiveColorId);
                if (_baseEmissive.maxColorComponent < 0.01f)
                    _baseEmissive = TeamUtil.AccentColor(team) * 2f;
            }
        }

        void Update()
        {
            bool shouldBeActive = (_powered == null || _powered.IsPowered) &&
                                  (_health == null || _health.IsAlive);
            if (shouldBeActive != _active)
                SetActive(shouldBeActive);

            if (_active && _renderer != null && _hasEmissive)
            {
                float pulse = 0.65f + 0.35f * Mathf.Sin(Time.time * pulseSpeed);
                _renderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissiveColorId, _baseEmissive * pulse);
                _renderer.SetPropertyBlock(_mpb);
            }
        }

        void SetActive(bool active)
        {
            _active = active;
            if (triggerCollider != null) triggerCollider.enabled = active;
            if (solidCollider != null) solidCollider.enabled = active;
            if (_renderer != null) _renderer.enabled = active;
            if (!active) _entrySide.Clear();
        }

        Team TeamOf(Collider other)
        {
            var h = other.GetComponentInParent<Health>();
            if (h != null) return h.team;
            var t = other.GetComponentInParent<TargetableEntity>();
            return t != null ? t.team : Team.Neutral;
        }

        void OnTriggerEnter(Collider other)
        {
            if (!_active || other == null) return;

            if (!TeamUtil.IsHostile(team, TeamOf(other)))
            {
                // Friendlies phase through the solid plate.
                if (solidCollider != null)
                    Physics.IgnoreCollision(solidCollider, other, true);
                return;
            }

            float side = Mathf.Sign(Vector3.Dot(
                other.transform.position - transform.position, transform.forward));
            if (side == 0f) side = 1f;
            _entrySide[other] = side;
        }

        void OnTriggerStay(Collider other)
        {
            if (!_active || other == null) return;
            if (!_entrySide.TryGetValue(other, out float side)) return;

            Vector3 normal = transform.forward * side; // points back toward entry side

            var motor = other.GetComponentInParent<PlayerMotor>();
            if (motor != null)
            {
                Vector3 v = motor.Velocity;
                float outward = Vector3.Dot(v, normal);
                if (outward < pushSpeed)
                    v += normal * (pushSpeed - outward);
                motor.SetVelocity(v);
                return;
            }

            var rb = other.attachedRigidbody;
            if (rb != null && !rb.isKinematic)
            {
                Vector3 v = rb.linearVelocity;
                float outward = Vector3.Dot(v, normal);
                if (outward < pushSpeed)
                    v += normal * (pushSpeed - outward);
                rb.linearVelocity = v;
            }
        }

        void OnTriggerExit(Collider other)
        {
            if (other != null) _entrySide.Remove(other);
        }
    }
}
