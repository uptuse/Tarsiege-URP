using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Spins the exposed disc chambered in the Blood Eagle Spinfusor's top cradle
    /// (both the 1P and 3P viewmodels get one). Idles at a lazy rotation; when a
    /// shot is detected the disc "re-chambers": scales from zero back to full over
    /// rechamberSeconds with a fast spin-up, selling the Tribes next-disc-loads
    /// fantasy. Fire detection is inference-only — the "disc_be" ammo count
    /// dropping while the Blood Eagle Spinfusor is the current weapon — so this
    /// component needs no hooks in the weapon framework.
    /// </summary>
    public class BEDiscCradle : MonoBehaviour
    {
        public const string AmmoType = "disc_be";
        public const string WeaponId = "SpinfusorBE";
        /// <summary>Resources subfolder holding the BE spinfusor meshes/materials.</summary>
        public const string ResourceDir = "BES/";

        [Tooltip("Idle disc rotation, deg/s.")]
        public float idleSpinDegPerSec = 140f;
        [Tooltip("Extra spin while re-chambering, deg/s.")]
        public float rechamberSpinDegPerSec = 1800f;
        public float rechamberSeconds = 0.35f;

        AmmoInventory _ammo;
        WeaponController _weapons;
        Quaternion _baseLocalRotation;
        Vector3 _baseLocalScale;
        int _lastAmmo = -1;
        float _rechamber = 1f;   // 0 = just fired, 1 = fully chambered
        float _spinDeg;

        void Awake()
        {
            _baseLocalRotation = transform.localRotation;
            _baseLocalScale = transform.localScale;
        }

        void OnEnable()
        {
            if (_ammo == null) _ammo = GetComponentInParent<AmmoInventory>();
            if (_weapons == null) _weapons = GetComponentInParent<WeaponController>();
            _lastAmmo = _ammo != null ? _ammo.GetAmmo(AmmoType) : -1;
            _rechamber = 1f;
            transform.localScale = _baseLocalScale;
        }

        void Update()
        {
            if (_ammo != null)
            {
                int ammo = _ammo.GetAmmo(AmmoType);
                bool held = _weapons == null || _weapons.Current == null ||
                            _weapons.Current.weaponId == WeaponId;
                if (_lastAmmo >= 0 && ammo < _lastAmmo && held)
                    _rechamber = 0f;
                _lastAmmo = ammo;
            }

            float dt = Time.deltaTime;
            if (_rechamber < 1f)
                _rechamber = Mathf.Min(1f, _rechamber + dt / Mathf.Max(0.05f, rechamberSeconds));

            // Smoothstep scale-in; spin fast while loading, settle to idle.
            float s = _rechamber * _rechamber * (3f - 2f * _rechamber);
            transform.localScale = _baseLocalScale * Mathf.Max(0.001f, s);
            _spinDeg += (idleSpinDegPerSec + (1f - _rechamber) * rechamberSpinDegPerSec) * dt;
            if (_spinDeg > 360000f) _spinDeg -= 360000f;
            transform.localRotation = _baseLocalRotation * Quaternion.AngleAxis(_spinDeg, Vector3.up);
        }
    }
}
