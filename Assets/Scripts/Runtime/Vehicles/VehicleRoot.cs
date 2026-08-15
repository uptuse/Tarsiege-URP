using System;
using UnityEngine;

using Tarsiege.Simulation;
namespace Tarsiege
{
    /// <summary>
    /// Root glue on every vehicle prefab: wires VehicleDefinition values into
    /// Health / Rigidbody / EnergyPool, blows up + ejects everyone on death, and
    /// relays missile lock warnings to the pilot HUD.
    /// </summary>
    public class VehicleRoot : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public VehicleDefinition def; // forge-set

        /// <summary>True for 1 s after a missile lock warning targeted this vehicle. VehicleHud reads this.</summary>
        [HideInInspector] public bool IncomingLock;

        public event Action LockWarned;

        Health _health;
        Rigidbody _rb;
        EnergyPool _energy;
        TargetableEntity _targetable;
        VehicleSeat[] _seats;
        float _lockWarnUntil;
        bool _exploded;

        void Awake()
        {
            _health = GetComponent<Health>();
            _rb = GetComponent<Rigidbody>();
            _energy = GetComponent<EnergyPool>();
            _targetable = GetComponent<TargetableEntity>();
            _seats = GetComponentsInChildren<VehicleSeat>(true);

            // Safety wiring — PrefabForge sets these on the prefab; re-apply from def.
            if (def != null)
            {
                if (_health != null)
                {
                    _health.maxHealth = def.maxHealth;
                    _health.category = HealthCategory.Vehicle;
                    _health.destroyOnDeath = true;
                    if (string.IsNullOrEmpty(_health.displayName))
                        _health.displayName = def.displayName;
                    _health.SetHealth(def.maxHealth);
                }
                if (_rb != null) _rb.mass = def.mass;
                if (_energy != null)
                {
                    _energy.capacity = def.energyCapacity;
                    _energy.regenPerSecond = def.energyRegen;
                }
            }
        }

        void OnEnable()
        {
            if (_health != null) _health.Died += OnDied;
            MissileLock.LockWarning += OnLockWarning;
        }

        void OnDisable()
        {
            if (_health != null) _health.Died -= OnDied;
            MissileLock.LockWarning -= OnLockWarning;
        }

        void Update()
        {
            if (IncomingLock && Time.time >= _lockWarnUntil)
                IncomingLock = false;
        }

        void OnLockWarning(TargetableEntity target)
        {
            if (target == null || _targetable == null || target != _targetable) return;
            IncomingLock = true;
            _lockWarnUntil = Time.time + 1f;
            LockWarned?.Invoke();
        }

        void OnDied(Health h, DamageInfo info)
        {
            if (_exploded) return;
            _exploded = true;

            // Eject everyone first so the avatar shell is unparented before the root
            // GameObject is destroyed (Health.destroyOnDeath). ForceEject adds +10 up.
            if (_seats != null)
            {
                foreach (var seat in _seats)
                {
                    if (seat != null && seat.IsOccupied)
                        seat.ForceEject(Vector3.zero);
                }
            }

            if (def != null)
            {
                Explosion.Apply(transform.position, def.explosionDamage, def.explosionRadius,
                    2000f, DamageType.Explosive,
                    _health != null ? _health.team : Team.Neutral, gameObject);
            }

            FxUtil.Spawn("FX_Explosion_L", transform.position, Quaternion.identity, 3.8f);
        }
    }
}
