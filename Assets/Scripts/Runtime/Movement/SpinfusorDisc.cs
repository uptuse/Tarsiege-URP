using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Spins the disc sitting in the Spinfusor's cradle. The weapon's whole premise
    /// is a mag-lev cannon that spins a disc up and flings it, so the loaded disc
    /// idles slowly, vanishes on the shot, then scales back in while spinning down
    /// from a fast rate over the weapon's refire — reading as "chambering the next
    /// disc and spinning it up".
    ///
    /// Baked onto the "Disc" node of VM_/W3P_weapon_spinfusor by
    /// CharacterForge.AddPartsViewmodel. Purely cosmetic: it never gates firing, and
    /// a missing WeaponController just leaves the disc idling.
    /// </summary>
    public class SpinfusorDisc : MonoBehaviour
    {
        [Tooltip("Idle spin, degrees/second.")]
        public float idleSpin = 90f;
        [Tooltip("Spin right after a fresh disc seats, degrees/second.")]
        public float chargedSpin = 1400f;
        [Tooltip("Fraction of the refire the cradle sits empty before the next disc seats.")]
        [Range(0f, 0.9f)] public float emptyFraction = 0.35f;

        WeaponController _weapons;
        bool _subscribed;

        // 0 = just fired (cradle empty), 1 = fully seated and idling.
        float _cycle = 1f;
        float _cycleRate;   // 1/seconds; 0 = no reload in flight

        void Awake() => _weapons = GetComponentInParent<WeaponController>(true);

        void OnEnable()
        {
            if (_weapons == null) _weapons = GetComponentInParent<WeaponController>(true);
            Subscribe();
            // Re-selecting the weapon presents a loaded disc, not a half-chambered one.
            _cycle = 1f;
            _cycleRate = 0f;
            transform.localScale = Vector3.one;
        }

        void OnDisable()
        {
            if (_weapons != null && _subscribed)
            {
                _weapons.Fired -= OnFired;
                _subscribed = false;
            }
        }

        void Subscribe()
        {
            if (_weapons != null && !_subscribed)
            {
                _weapons.Fired += OnFired;
                _subscribed = true;
            }
        }

        void OnFired(WeaponDefinition def)
        {
            // The socket is shared with any weapon mapped to this viewmodel; only the
            // disc launcher drives the cradle.
            if (def == null || def.weaponId != "Spinfusor") return;
            _cycle = 0f;
            _cycleRate = 1f / Mathf.Max(0.05f, def.fireInterval);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (_cycleRate > 0f)
            {
                _cycle = Mathf.Min(1f, _cycle + _cycleRate * dt);
                if (_cycle >= 1f) _cycleRate = 0f;
            }

            // Seat: nothing visible until emptyFraction of the refire has passed, then
            // the new disc scales in over the remainder.
            float seat = Mathf.InverseLerp(emptyFraction, 1f, _cycle);
            transform.localScale = Vector3.one * seat;

            // Spun hot the moment it seats, settling to the idle rate as it finishes.
            float spin = Mathf.Lerp(chargedSpin, idleSpin, seat * seat);
            transform.Rotate(0f, spin * dt, 0f, Space.Self);
        }
    }
}
