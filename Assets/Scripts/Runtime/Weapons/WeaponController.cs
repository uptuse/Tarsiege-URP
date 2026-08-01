using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared firing framework: slot management, semi/auto fire loop, chaingun
    /// spinup + spread bloom, energy/ammo gating, beam ticking with a LineRenderer,
    /// grenade toss and mine drop. Self-initializes in Awake from sibling components;
    /// turrets/vehicles may call Initialize explicitly.
    /// </summary>
    public class WeaponController : MonoBehaviour
    {
        public Transform muzzle; // set by PrefabForge

        GameObject _owner;
        Team _team = Team.Alpha;
        Func<Vector3> _velocitySupplier;
        EnergyPool _energy;
        AmmoInventory _ammo;
        PlayerAvatar _avatar;
        AudioSource _audio;
        MissileLock _missileLock;
        LineRenderer _beamLine;
        ViewmodelController _viewmodel;

        readonly List<WeaponDefinition> _slots = new List<WeaponDefinition>();
        int _slot;
        bool _fireHeld;
        bool _triggerQueued;
        float _nextFireTime;
        float _spinupTime;
        float _bloom;

        WeaponDefinition _grenadeDef;
        bool _grenadeDefLoaded;
        DeployableWeaponDef _mineDef;
        bool _mineDefLoaded;

        public WeaponDefinition Current => _slot >= 0 && _slot < _slots.Count ? _slots[_slot] : null;
        public int CurrentSlot => _slot;
        public IReadOnlyList<WeaponDefinition> Slots => _slots;
        public event Action<WeaponDefinition> WeaponChanged;

        /// <summary>
        /// Raised once per shot of the selected weapon, after the muzzle FX and sound.
        /// Grenades and mines do not raise it — they are not slot weapons. Viewmodel
        /// flourishes (the Spinfusor's disc re-chamber) hang off this.
        /// </summary>
        public event Action<WeaponDefinition> Fired;

        public float CurrentSpreadDegrees
        {
            get
            {
                var hs = Current as HitscanWeaponDef;
                return hs != null ? hs.GetSpread(_bloom) : 0f;
            }
        }

        public float SpinupFraction
        {
            get
            {
                var hs = Current as HitscanWeaponDef;
                if (hs == null || hs.spinupSeconds <= 0f) return 1f;
                return Mathf.Clamp01(_spinupTime / hs.spinupSeconds);
            }
        }

        void Awake()
        {
            _owner = gameObject;
            _energy = GetComponent<EnergyPool>();
            _ammo = GetComponent<AmmoInventory>();
            _avatar = GetComponent<PlayerAvatar>();
            _audio = GetComponent<AudioSource>();
            _viewmodel = GetComponent<ViewmodelController>();

            var health = GetComponent<Health>();
            if (health != null) _team = health.team;

            var motor = GetComponent<PlayerMotor>();
            if (motor != null)
            {
                PlayerMotor m = motor;
                _velocitySupplier = () => m.Velocity;
            }

            _missileLock = GetComponent<MissileLock>();
            if (_missileLock == null) _missileLock = gameObject.AddComponent<MissileLock>();
            _missileLock.team = _team;

            CreateBeamLine();
        }

        public void Initialize(GameObject owner, Team team, Func<Vector3> velocitySupplier,
            EnergyPool energy, AmmoInventory ammo)
        {
            if (owner != null) _owner = owner;
            _team = team;
            if (velocitySupplier != null) _velocitySupplier = velocitySupplier;
            if (energy != null) _energy = energy;
            if (ammo != null) _ammo = ammo;
            if (_missileLock != null) _missileLock.team = team;
        }

        public void SetLoadout(List<WeaponDefinition> defs)
        {
            StopBeam(Current as BeamWeaponDef);
            _slots.Clear();
            if (defs != null)
                foreach (var def in defs)
                    if (def != null) _slots.Add(def);

            if (_ammo != null)
                foreach (var def in _slots)
                    if (!string.IsNullOrEmpty(def.ammoType))
                        _ammo.RegisterCap(def.ammoType, def.maxAmmo);

            _slot = 0;
            _bloom = 0f;
            _spinupTime = 0f;
            _triggerQueued = false;
            WeaponChanged?.Invoke(Current);
        }

        public void SelectSlot(int index)
        {
            if (index < 0 || index >= _slots.Count || index == _slot) return;
            StopBeam(Current as BeamWeaponDef);
            _slot = index;
            _bloom = 0f;
            _spinupTime = 0f;
            _triggerQueued = false;
            WeaponChanged?.Invoke(Current);
        }

        public void Cycle(int dir)
        {
            if (_slots.Count == 0) return;
            SelectSlot(((_slot + dir) % _slots.Count + _slots.Count) % _slots.Count);
        }

        public void SetFireHeld(bool held)
        {
            if (held && !_fireHeld) _triggerQueued = true;
            _fireHeld = held;
            if (!held) _triggerQueued = false;
        }

        void Update()
        {
            WeaponDefinition def = Current;
            float dt = Time.deltaTime;

            // Missile lock only seeks while a homing weapon is out.
            if (_missileLock != null)
            {
                var pw = def as ProjectileWeaponDef;
                _missileLock.seeking = pw != null && pw.homing;
                _missileLock.aimTransform = muzzle != null ? muzzle : transform;
            }

            var beam = def as BeamWeaponDef;
            if (beam != null)
            {
                if (_fireHeld)
                {
                    FireContext ctx = BuildContext(def);
                    Vector3 end = beam.BeamTick(ctx, dt);
                    UpdateBeamLine(beam, ctx.origin, end);
                }
                else
                {
                    StopBeam(beam);
                }
                return;
            }
            if (_beamLine != null && _beamLine.enabled) _beamLine.enabled = false;

            var hs = def as HitscanWeaponDef;
            bool spun = true;
            if (hs != null && hs.spinupSeconds > 0f)
            {
                if (_fireHeld) _spinupTime = Mathf.Min(hs.spinupSeconds, _spinupTime + dt);
                else _spinupTime = Mathf.Max(0f, _spinupTime - dt);
                spun = _spinupTime >= hs.spinupSeconds;
            }

            bool wantsFire = def != null && (def.IsAutomatic ? (_fireHeld && spun) : _triggerQueued);
            bool fired = false;
            if (wantsFire && Time.time >= _nextFireTime)
            {
                fired = TryFire(def);
                if (fired) _nextFireTime = Time.time + Mathf.Max(0.05f, def.fireInterval);
                _triggerQueued = false;
            }

            if (hs != null)
            {
                bool sustaining = hs.automatic && _fireHeld && spun;
                if (sustaining || fired)
                {
                    float maxBloom = Mathf.Max(0f, hs.maxSpreadDegrees - hs.spreadDegrees);
                    _bloom = Mathf.Min(maxBloom, _bloom + hs.spreadBloomPerSecond * dt);
                }
                else
                {
                    _bloom = Mathf.Max(0f, _bloom - hs.spreadDecayPerSecond * dt);
                }
            }
            else
            {
                _bloom = 0f;
            }
        }

        bool TryFire(WeaponDefinition def)
        {
            if (def == null) return false;

            var proj = def as ProjectileWeaponDef;
            if (proj != null && proj.homing &&
                (_missileLock == null || _missileLock.LockedTarget == null)) return false;

            var hs = def as HitscanWeaponDef;
            if (hs != null && hs.energyScaled &&
                (_energy == null || _energy.Value < hs.minEnergyToFire)) return false;

            if (def.energyCostPerShot > 0f &&
                (_energy == null || _energy.Value < def.energyCostPerShot)) return false;

            var deploy = def as DeployableWeaponDef;
            if (deploy != null)
            {
                if (!string.IsNullOrEmpty(def.ammoType) && _ammo != null &&
                    _ammo.GetAmmo(def.ammoType) < def.ammoPerShot) return false;
                FireContext dctx = BuildContext(def);
                if (!deploy.TryPlace(dctx)) return false;
                if (!string.IsNullOrEmpty(def.ammoType) && _ammo != null)
                    _ammo.TryConsume(def.ammoType, def.ammoPerShot);
                if (def.energyCostPerShot > 0f && _energy != null)
                    _energy.TryDrain(def.energyCostPerShot);
                PostFire(def);
                return true;
            }

            if (!string.IsNullOrEmpty(def.ammoType) && _ammo != null &&
                !_ammo.TryConsume(def.ammoType, def.ammoPerShot)) return false;
            if (def.energyCostPerShot > 0f && !_energy.TryDrain(def.energyCostPerShot)) return false;

            FireContext ctx = BuildContext(def);
            def.Fire(ctx);
            PostFire(def);
            return true;
        }

        void PostFire(WeaponDefinition def)
        {
            // Muzzle FLASH spawns at the visible viewmodel barrel tip when one is
            // active; the ballistic muzzle (fire origin/direction) is unchanged.
            Transform flashAt = _viewmodel != null && _viewmodel.MuzzleVisual != null
                ? _viewmodel.MuzzleVisual : muzzle;
            if (def.muzzleFlashPrefab != null && flashAt != null)
            {
                GameObject fx = ObjectPool.Rent(def.muzzleFlashPrefab, flashAt.position, flashAt.rotation);
                if (fx != null) ObjectPool.ReturnAfter(fx, 0.5f);
            }
            if (_audio != null && def.fireSound != null)
                _audio.PlayOneShot(def.fireSound);
            if (_avatar != null) _avatar.MarkFired();
            Fired?.Invoke(def);
        }

        public void ThrowGrenade()
        {
            if (_ammo == null || !_ammo.TryUseGrenade()) return;

            if (!_grenadeDefLoaded)
            {
                _grenadeDef = Resources.Load<WeaponDefinition>(TarsiegePaths.WeaponDir + "HandGrenade");
                _grenadeDefLoaded = true;
            }
            if (_grenadeDef == null)
            {
                _ammo.AddGrenades(1); // refund
                Debug.LogWarning("[WeaponController] Missing 'HandGrenade' weapon def");
                return;
            }

            FireContext ctx = BuildContext(_grenadeDef);
            _grenadeDef.Fire(ctx); // def carries muzzleSpeed 20 + inherit 1.0
            if (_avatar != null) _avatar.MarkFired();
        }

        public void DropMine()
        {
            if (_ammo == null || _ammo.Mines <= 0) return;

            if (!_mineDefLoaded)
            {
                _mineDef = Resources.Load<DeployableWeaponDef>(TarsiegePaths.WeaponDir + "Mine");
                _mineDefLoaded = true;
            }
            if (_mineDef == null)
            {
                Debug.LogWarning("[WeaponController] Missing 'Mine' weapon def");
                return;
            }

            FireContext ctx = BuildContext(_mineDef);
            ctx.origin = transform.position + Vector3.up * 0.6f;
            ctx.direction = (transform.forward * 0.4f + Vector3.down).normalized;
            if (_mineDef.TryPlace(ctx))
            {
                _ammo.TryUseMine();
                if (_avatar != null) _avatar.MarkFired();
            }
        }

        FireContext BuildContext(WeaponDefinition def)
        {
            Transform m = muzzle != null ? muzzle : transform;
            var hs = def as HitscanWeaponDef;
            return new FireContext
            {
                origin = m.position,
                direction = m.forward,
                shooterVelocity = _velocitySupplier != null ? _velocitySupplier() : Vector3.zero,
                team = _team,
                owner = _owner,
                lockTarget = _missileLock != null ? _missileLock.LockedTarget : null,
                energyPool = _energy,
                spreadDegrees = hs != null ? hs.GetSpread(_bloom) : 0f
            };
        }

        // --- Beam line ---

        void CreateBeamLine()
        {
            var go = new GameObject("BeamLine");
            go.transform.SetParent(transform, false);
            _beamLine = go.AddComponent<LineRenderer>();
            _beamLine.positionCount = 2;
            _beamLine.startWidth = 0.08f;
            _beamLine.endWidth = 0.04f;
            _beamLine.useWorldSpace = true;
            _beamLine.enabled = false;

            Shader shader = UrpShaders.Find(UrpShaders.Unlit);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null) _beamLine.material = new Material(shader);
        }

        void UpdateBeamLine(BeamWeaponDef beam, Vector3 from, Vector3 to)
        {
            if (_beamLine == null) return;
            bool visible = (to - from).sqrMagnitude > 0.01f;
            _beamLine.enabled = visible;
            if (!visible) return;
            _beamLine.SetPosition(0, from);
            _beamLine.SetPosition(1, to);
            _beamLine.startColor = beam.beamColor;
            _beamLine.endColor = beam.beamColor;
            Material mat = _beamLine.material;
            if (mat != null)
            {
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", beam.beamColor);
                else if (mat.HasProperty("_Color")) mat.SetColor("_Color", beam.beamColor);
            }
        }

        void StopBeam(BeamWeaponDef beam)
        {
            if (beam != null) beam.BeamStop();
            if (_beamLine != null) _beamLine.enabled = false;
        }
    }
}
