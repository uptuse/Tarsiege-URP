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

        static readonly int TeamPrimaryId = Shader.PropertyToID("_TeamPrimary");
        static readonly int TeamSecondaryId = Shader.PropertyToID("_TeamSecondary");
        static readonly int TeamAccentId = Shader.PropertyToID("_TeamAccent");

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
        Team _lastVisualTeam = (Team)(-1);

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
            RefreshTeamVisual(true);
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
            RefreshTeamVisual(false);
        }

        /// <summary>
        /// Recolours only materials that opt into Tarsiege/TeamRecolor. The shader
        /// performs keyed replacement inside the authored albedo, so hull scratches,
        /// decals, normals and roughness survive instead of becoming a flat tint.
        /// VehicleStation assigns Health.team immediately after Instantiate; polling
        /// that tiny value lets the visual catch that post-Awake handoff and vehicle
        /// theft/team reassignment without adding simulation state.
        /// </summary>
        void RefreshTeamVisual(bool force)
        {
            // Awake normally caches this, but keeping the presentation hook
            // self-healing also covers editor prefab previews and unusual enable order.
            if (_health == null)
                _health = GetComponent<Health>();
            Team team = _health != null ? _health.team : Team.Neutral;
            if (!force && team == _lastVisualTeam) return;
            _lastVisualTeam = team;

            Color primary = TeamUtil.BodyPaintColor(team);
            Color secondary = TeamUtil.BodySecondaryPaintColor(team);
            Color accent = TeamUtil.AccentColor(team);
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null || !material.HasProperty(TeamPrimaryId)) continue;
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block, i);
                    block.SetColor(TeamPrimaryId, primary);
                    block.SetColor(TeamSecondaryId, secondary);
                    block.SetColor(TeamAccentId, accent);
                    renderer.SetPropertyBlock(block, i);
                }
            }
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

            // Explosion scale now communicates vehicle class instead of giving the
            // Sparrow and the troop carriers the same presentation. Gameplay damage
            // remains the single Definition-driven Explosion.Apply call above.
            float mass = def != null ? def.mass : (_rb != null ? _rb.mass : 900f);
            string primaryFx = mass < 650f ? "FX_Explosion_M" : "FX_Explosion_L";
            float lifetime = mass < 650f ? 3f : 4.1f;
            FxUtil.Spawn(primaryFx, transform.position, Quaternion.identity, lifetime);

            if (mass >= 2500f)
            {
                Vector3 right = transform.right * 2.2f;
                Vector3 forward = transform.forward * 1.8f;
                FxUtil.Spawn("FX_Explosion_M", transform.position + right + forward,
                    Quaternion.identity, 3.2f);
                FxUtil.Spawn("FX_Explosion_M", transform.position - right - forward,
                    Quaternion.identity, 3.2f);
                FxUtil.Spawn("FX_Sparks", transform.position + Vector3.up,
                    Quaternion.identity, 2.4f);
            }
        }
    }
}
