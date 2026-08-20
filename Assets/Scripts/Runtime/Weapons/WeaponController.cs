using System;
using System.Collections.Generic;
using UnityEngine;
using Tarsiege.Simulation;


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
        [SimField(SimFieldClass.SimConfig)]
        public Transform muzzle; // set by PrefabForge

        [SimField(SimFieldClass.SimConfig)]
        GameObject _owner;
        [SimField(SimFieldClass.SimConfig)]
        Team _team = Team.Alpha;
        [SimField(SimFieldClass.DerivedCache)]
        Func<Vector3> _velocitySupplier;
        [SimField(SimFieldClass.DerivedCache)]
        EnergyPool _energy;
        [SimField(SimFieldClass.DerivedCache)]
        AmmoInventory _ammo;
        [SimField(SimFieldClass.DerivedCache)]
        PackController _packs;
        [SimField(SimFieldClass.Presentation)]
        PlayerAvatar _avatar;
        [SimField(SimFieldClass.DerivedCache)]
        MissileLock _missileLock;
        [SimField(SimFieldClass.Presentation)]
        LineRenderer _beamLine;
        [SimField(SimFieldClass.Presentation)]
        ViewmodelController _viewmodel;

        [SimField(SimFieldClass.SimConfig)]
        readonly List<WeaponDefinition> _slots = new List<WeaponDefinition>();
        [SimField(SimFieldClass.SimConfig)]
        readonly List<uint> _slotWeaponTypeIds = new List<uint>();
        [SimField(SimFieldClass.SimConfig)]
        readonly List<uint> _slotAmmoTypeIds = new List<uint>();
        [SimField(SimFieldClass.SimState)]
        int _slot;
        [SimField(SimFieldClass.SimState)]
        bool _fireHeld;
        [SimField(SimFieldClass.SimState)]
        bool _triggerQueued;
        [SimField(SimFieldClass.SimState)]
        SimTick _nextFireTick;
        [SimField(SimFieldClass.SimState)]
        float _spinupTime;
        [SimField(SimFieldClass.SimState)]
        float _bloom;
        [SimField(SimFieldClass.SimConfig)]
        float _deterministicSpreadOverrideDegrees = -1f;
        [SimField(SimFieldClass.SimConfig)]
        bool _hasDeterministicAimPoint;
        [SimField(SimFieldClass.SimConfig)]
        Vector3 _deterministicAimPoint;



        [SimField(SimFieldClass.DerivedCache)]
        WeaponDefinition _grenadeDef;
        [SimField(SimFieldClass.DerivedCache)]
        bool _grenadeDefLoaded;
        [SimField(SimFieldClass.DerivedCache)]
        DeployableWeaponDef _mineDef;
        [SimField(SimFieldClass.DerivedCache)]
        bool _mineDefLoaded;

        public WeaponDefinition Current => _slot >= 0 && _slot < _slots.Count ? _slots[_slot] : null;
        public int CurrentSlot => _slot;

        /// <summary>
        /// The held-trigger LEVEL, read-only.
        ///
        /// <para>It is already on the wire: <c>FireHeld</c> is bit 0 of
        /// <c>WeaponControllerState</c>'s flag byte, component 4 of the D-6 avatar baseline, and
        /// <c>BaselineApplySystem</c> restores it onto every client-side avatar — owner and remote
        /// proxy alike. That makes it the one replicated atom that describes a CONTINUOUS weapon:
        /// a beam advances no <c>NextFireTick</c>, so the shot-derived
        /// <c>ReplicatedWeaponFireCue</c> is structurally blind to it and this level is not.
        /// <see cref="ReplicatedBeamCue"/> is the reader.</para>
        ///
        /// <para>Two different peers write it and both are correct: on a client that owns this
        /// avatar the local input relay sets it the instant the trigger moves, and the baseline
        /// apply confirms the server's copy a round trip later; on a remote proxy the relay is
        /// disabled and the baseline is the only writer. One field, zero-latency where the input
        /// is, replicated where it is not.</para>
        /// </summary>
        public bool FireHeld => _fireHeld;

        /// <summary>
        /// True while THIS peer's own weapon step is drawing the beam — offline, or a listen host
        /// stepping its own avatar. <see cref="ReplicatedBeamCue"/> reads it to stand down rather
        /// than draw a second line on top of this one.
        /// </summary>
        public bool BeamLineActive => _beamLine != null && _beamLine.enabled;
        public IReadOnlyList<WeaponDefinition> Slots => _slots;
        /// <summary>
        /// The barrel the player can actually see. Presentation effects use this while
        /// simulation continues to use <see cref="muzzle"/> for authoritative aim.
        /// Keeping the selection here makes flash, auxiliary FX and tracer origins agree.
        /// </summary>
        public Transform VisualMuzzle =>
            _viewmodel != null && _viewmodel.MuzzleVisual != null
                ? _viewmodel.MuzzleVisual
                : muzzle;
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<WeaponDefinition> WeaponChanged;

        /// <summary>
        /// Raised once per shot of the selected weapon, after the muzzle FX and sound.
        /// Grenades and mines do not raise it — they are not slot weapons. Viewmodel
        /// flourishes (the Spinfusor's disc re-chamber) hang off this.
        /// </summary>
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<WeaponDefinition> Fired;

        public float CurrentSpreadDegrees
        {
            get
            {
                var hs = Current as HitscanWeaponDef;
                if (hs == null) return 0f;
                return _deterministicSpreadOverrideDegrees >= 0f
                    ? _deterministicSpreadOverrideDegrees
                    : hs.GetSpread(_bloom);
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
            _packs = GetComponent<PackController>();
            _avatar = GetComponent<PlayerAvatar>();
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

#if !UNITY_SERVER
            CreateBeamLine();

            // The beam cue installs itself where the beam line does, and for the same reason: a
            // dedicated server renders and hears nothing, and every other composition — offline,
            // listen host, owning client, remote proxy — needs the cue with no wiring of its own.
            // Installing it here rather than from the networking layer is deliberate: the network
            // path only runs on a peer that receives baselines, and beams are silent OFFLINE too
            // (the beam branch of StepWeaponsAndActions has never reached PostFire, so no beam
            // weapon in this game has ever played the fireSound its asset authors).
            //
            // Inert on a controller that holds no BeamWeaponDef, which is why a turret or a
            // vehicle gun carrying one costs nothing.
            if (GetComponent<ReplicatedBeamCue>() == null)
                gameObject.AddComponent<ReplicatedBeamCue>();
#endif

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
            // Resolve all authored names at the loadout-binding boundary. The simulation tick
            // consumes only the parallel StableContentId table below.
            var nextSlots = new List<WeaponDefinition>();
            var nextAmmoTypeIds = new List<uint>();
            var nextWeaponTypeIds = new List<uint>();
            if (defs != null)
            {
                foreach (WeaponDefinition def in defs)
                {
                    if (def == null) continue;

                    if (!WeaponTypeIds.TryFromLegacyWeaponId(
                            def.weaponId, out StableContentId weaponId))
                        throw new InvalidOperationException(
                            $"Weapon '{def.name}' has no registered StableContentId.");

                    uint ammoTypeRaw = 0;
                    if (!string.IsNullOrEmpty(def.ammoType))
                    {
                        if (!AmmoTypeIds.TryFromLegacyToken(
                                def.ammoType, out StableContentId ammoType))
                            throw new InvalidOperationException(
                                $"Weapon '{def.name}' has unknown ammo token '{def.ammoType}'.");
                        if (def.ammoPerShot <= 0)
                            throw new InvalidOperationException(
                                $"Weapon '{def.name}' has non-positive ammoPerShot.");
                        if (def.maxAmmo < 0)
                            throw new InvalidOperationException(
                                $"Weapon '{def.name}' has negative maxAmmo.");
                        ammoTypeRaw = ammoType.Value;
                    }

                    nextSlots.Add(def);
                    nextWeaponTypeIds.Add(weaponId.Value);
                    nextAmmoTypeIds.Add(ammoTypeRaw);
                }
            }

            StopBeam(Current as BeamWeaponDef);
            _slots.Clear();
            _slots.AddRange(nextSlots);
            _slotWeaponTypeIds.Clear();
            _slotWeaponTypeIds.AddRange(nextWeaponTypeIds);
            _slotAmmoTypeIds.Clear();
            _slotAmmoTypeIds.AddRange(nextAmmoTypeIds);

            if (_ammo != null)
            {
                for (int i = 0; i < _slots.Count; i++)
                {
                    uint ammoTypeRaw = _slotAmmoTypeIds[i];
                    if (ammoTypeRaw != 0)
                        _ammo.RegisterCap(
                            new StableContentId(ammoTypeRaw),
                            _slots[i].maxAmmo);
                }
            }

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

/// <summary>
        /// Evidence/test hook for a deterministic hitscan stream. A negative value restores the
        /// weapon's authored spread. Shipping input never calls this method.
        /// </summary>
        public void SetDeterministicSpreadOverrideForTests(float degrees)
        {
            _deterministicSpreadOverrideDegrees = degrees < 0f ? -1f : Mathf.Max(0f, degrees);
        }

/// <summary>
        /// Evidence/test hook that aims the real weapon ray at a fixed world-space point.
        /// Shipping input never calls this method.
        /// </summary>
        public void SetDeterministicAimPointForTests(Vector3 point)
        {
            _deterministicAimPoint = point;
            _hasDeterministicAimPoint = true;
        }

        public void ClearDeterministicAimPointForTests()
        {
            _hasDeterministicAimPoint = false;
        }



        void NotifyPackWeaponFired(in SimTime time)
        {
            if (_packs == null) _packs = GetComponent<PackController>();
            if (_packs != null) _packs.NotifyWeaponFired(time);
        }

/// <summary>
        /// The legacy overload: no seeded stream, so weapon spread keeps
        /// <c>UnityEngine.Random</c>. Every caller outside the bound pipeline — the offline
        /// bot director, the EditMode weapon fixtures — lands here by construction rather
        /// than by opting out (C5 milestone 6).
        /// </summary>
        public void StepWeaponsAndActions(in SimTime time) =>
            StepWeaponsAndActions(time, null, default);

        public void StepWeaponsAndActions(
            in SimTime time,
            Tarsiege.Simulation.IDeterministicRngStreams rng,
            Tarsiege.Simulation.EntityId shooter)   // roster identity, for the caller's clarity
        {
            // Stamped before any branch can fire: every FireContext built during this step
            // carries THIS tick, so a projectile's SpawnTick, its lifecycle request tick
            // and its absolute ExpiryTick all come from one value read once.
            _stepTick = time.Tick.Value;
            _stepTickRate = time.TickRate;
            _stepRng = rng;
            if (_packs == null) _packs = GetComponent<PackController>();

            WeaponDefinition def = Current;
            float dt = (float)time.TickSeconds;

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
                    Vector3 end = beam.BeamTick(ctx, dt, out bool paintedSurface);
                    // Draw from the VISIBLE barrel; the beam was raycast from ctx.origin
                    // (camera) and still is, so what it hits is unchanged.
                    UpdateBeamLine(beam, ctx.VisualOrigin, end);
                    _beamPainting = paintedSurface;
                    _beamPaintPoint = end;
                    if ((end - ctx.origin).sqrMagnitude > 0.000001f)
                        NotifyPackWeaponFired(time);
                }
                else
                {
                    StopBeam(beam);
                }
                return;
            }
            // Belt and braces: slot changes already stop the beam, but a designation
            // left latched here would have SpotSystem refresh a spot forever.
            _beamPainting = false;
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
            if (wantsFire && SimDuration.HasExpired(time.Tick, _nextFireTick))
            {
                fired = TryFire(def, CurrentAmmoTypeRaw());
                if (fired)
                {
                    uint cooldownTicks = SimDuration.TicksFromSeconds(
                        Mathf.Max(0.05f, def.fireInterval), time.TickRate);
                    _nextFireTick = SimDuration.Deadline(time.Tick, cooldownTicks);
                    NotifyPackWeaponFired(time);
                }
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

ulong ComputeLoadoutFingerprint()
        {
            if (_slots.Count == 0)
            {
                if (_slotWeaponTypeIds.Count != 0)
                    throw new InvalidOperationException(
                        "Empty weapon loadout retained stable weapon IDs.");
                return 0UL;
            }

            if (_slots.Count != _slotWeaponTypeIds.Count)
                throw new InvalidOperationException(
                    "Weapon loadout and stable weapon table have different lengths.");

            var ids = new uint[_slotWeaponTypeIds.Count];
            for (int i = 0; i < _slotWeaponTypeIds.Count; i++)
            {
                uint raw = _slotWeaponTypeIds[i];
                if (raw == 0 ||
                    !WeaponTypeIds.IsRegistered(new StableContentId(raw)))
                    throw new InvalidOperationException(
                        $"Weapon loadout slot {i} has unknown StableContentId {raw}.");
                ids[i] = raw;
            }

            return WeaponControllerState.ComputeLoadoutFingerprint(ids);
        }

public WeaponControllerState CaptureSimulationState()
        {
            return new WeaponControllerState
            {
                Slot = _slot,
                NextFireTick = _nextFireTick.Value,
                SpinupSeconds = _spinupTime,
                Bloom = _bloom,
                FireHeld = _fireHeld,
                TriggerQueued = _triggerQueued,
                LoadoutFingerprint = ComputeLoadoutFingerprint()
            };
        }

public void RestoreSimulationState(in WeaponControllerState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid weapon state: {validation.Code}", nameof(state));

            ulong currentFingerprint = ComputeLoadoutFingerprint();
            if (state.LoadoutFingerprint != currentFingerprint)
                throw new InvalidOperationException(
                    $"Weapon loadout changed: capture=0x{state.LoadoutFingerprint:x16}, " +
                    $"current=0x{currentFingerprint:x16}.");

            if (_slots.Count == 0 ? state.Slot != 0 : state.Slot >= _slots.Count)
                throw new InvalidOperationException(
                    $"Weapon slot {state.Slot} is outside loadout size {_slots.Count}.");

            _slot = state.Slot;
            _nextFireTick = new SimTick(state.NextFireTick);
            _spinupTime = state.SpinupSeconds;
            _bloom = state.Bloom;
            _fireHeld = state.FireHeld;
            _triggerQueued = state.TriggerQueued;
        }




bool TryFire(WeaponDefinition def, uint ammoTypeRaw)
        {
            if (def == null) return false;

            bool usesAmmo = ammoTypeRaw != 0;
            StableContentId ammoType = default;
            if (usesAmmo)
            {
                ammoType = new StableContentId(ammoTypeRaw);
                if (!AmmoTypeIds.IsRegistered(ammoType))
                    throw new InvalidOperationException(
                        $"Weapon '{def.name}' resolved unknown ammo StableContentId {ammoTypeRaw}.");
            }

            // Homing weapons fire without a lock as straight dumbfire shots:
            // ProjectileWeaponDef.Fire already falls back to a plain Projectile when
            // ctx.lockTarget is null. The old hard gate (return false without a lock)
            // left the Missile Launcher silently inert against infantry, because
            // MissileLock only ever acquires vehicles/flyers/base structures (F0047).
            // TODO(lock design): when the lock-on/spotting chain lands (TargetingLaser
            // mortar-spotting chip + MissileLock HUD feedback), revisit whether
            // dumbfire stays or the gate returns WITH audible/reticle lock feedback.

            var hs = def as HitscanWeaponDef;
            if (hs != null && hs.energyScaled &&
                (_energy == null || _energy.Value < hs.minEnergyToFire)) return false;

            if (def.energyCostPerShot > 0f &&
                (_energy == null || _energy.Value < def.energyCostPerShot)) return false;

            var deploy = def as DeployableWeaponDef;
            if (deploy != null)
            {
                if (usesAmmo && _ammo != null &&
                    _ammo.GetAmmo(ammoType) < def.ammoPerShot) return false;
                FireContext dctx = BuildContext(def);
                if (!deploy.TryPlace(dctx)) return false;
                if (usesAmmo && _ammo != null)
                    _ammo.TryConsume(ammoType, def.ammoPerShot);
                if (def.energyCostPerShot > 0f && _energy != null)
                    _energy.TryDrain(def.energyCostPerShot);
                PostFire(def);
                return true;
            }

            if (usesAmmo && _ammo != null &&
                !_ammo.TryConsume(ammoType, def.ammoPerShot)) return false;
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
            Transform flashAt = VisualMuzzle;
            if (def.muzzleFlashPrefab != null && flashAt != null)
            {
                GameObject fx = ObjectPool.Rent(def.muzzleFlashPrefab, flashAt.position, flashAt.rotation);
                if (fx != null) ObjectPool.ReturnAfter(fx, 0.5f);
            }
            RuntimePresentationHooks.WeaponAudio?.Invoke(this, def);
            RuntimePresentationHooks.WeaponFireFeedback?.Invoke(this, def);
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
                direction = _hasDeterministicAimPoint &&
                            (_deterministicAimPoint - m.position).sqrMagnitude > 0.000001f
                                ? (_deterministicAimPoint - m.position).normalized
                                : m.forward,
                shooterVelocity = _velocitySupplier != null ? _velocitySupplier() : Vector3.zero,
                team = _team,
                owner = _owner,
                lockTarget = _missileLock != null ? _missileLock.LockedTarget : null,
                energyPool = _energy,
                spreadDegrees = hs != null ? CurrentSpreadDegrees : 0f,

                // COSMETIC ONLY — see FireContext.visualOrigin. This is the same
                // MuzzleVisual transform PostFire already uses for the flash; it now
                // also lets tracers and beams start at the gun instead of at the
                // camera. `origin` and `direction` above are untouched, so hit
                // resolution and everything that reaches simulation state are identical.
                visualOrigin = VisualMuzzle != null
                    ? VisualMuzzle.position
                    : Vector3.zero,

                // C5 milestone 5 — the bound seam. All four come from the tick that is
                // executing right now (_stepTick / _stepTickRate, stamped at the top of
                // StepWeaponsAndActions) and from the shooter's own projectile owner. When
                // there is no PackController, or it was never bound, shooterEntity stays 0
                // and every projectile this context fires takes the legacy path.
                shooterEntity = _packs != null ? _packs.OwnerEntity.Value : 0UL,
                simTick = _stepTick,
                tickRate = _stepTickRate,
                projectileOwner = _packs,

                // C5 milestone 6. Stamped by the same step, from the same context. The
                // stream is keyed on `shooterEntity` above — the SAME id the projectile
                // branch uses, deliberately, so a shot cannot be deterministic in its
                // flight and global in its spread.
                rng = _stepRng
            };
        }

        /// <summary>
        /// The EXECUTING authoritative tick, stamped once per step. It is
        /// <c>SimTime.Tick</c> from the pipeline's context — NOT the host's committed
        /// <c>CurrentTick</c>, which is still the previous tick while the pipeline runs,
        /// and not <c>SimTickScope</c>, which is a diagnostic.
        /// </summary>
        [SimField(SimFieldClass.TickScratch)]
        ulong _stepTick;
        [SimField(SimFieldClass.TickScratch)]
        ushort _stepTickRate;

        /// <summary>
        /// C5 milestone 6: the session's seeded streams for THIS step, or null when the
        /// caller is not the bound pipeline. Same stamping discipline as the tick above.
        /// </summary>
        [SimField(SimFieldClass.TickScratch)]
        Tarsiege.Simulation.IDeterministicRngStreams _stepRng;

        // --- Beam line ---

        // Recomputed from the beam raycast every tick and read only by the client-side
        // spot layer — never authoritative, never replicated. Same class as _beamLine.
        [SimField(SimFieldClass.Presentation)]
        bool _beamPainting;
        [SimField(SimFieldClass.Presentation)]
        Vector3 _beamPaintPoint;

        /// <summary>
        /// True while a held targeting laser is landing on solid geometry. Read-only
        /// state pulled by SpotSystem (harness) — the simulation layer never reaches
        /// into the spotting feature, so the dependency only ever points inward.
        /// </summary>
        public bool BeamPainting => _beamPainting;

        /// <summary>World point the laser is designating; only meaningful while <see cref="BeamPainting"/>.</summary>
        public Vector3 BeamPaintPoint => _beamPaintPoint;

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
            _beamPainting = false;
            if (_beamLine != null) _beamLine.enabled = false;
        }


uint CurrentAmmoTypeRaw()
        {
            if (_slots.Count != _slotAmmoTypeIds.Count)
                throw new InvalidOperationException(
                    "Weapon loadout and stable ammo table have different lengths.");
            if (_slot < 0 || _slot >= _slotAmmoTypeIds.Count) return 0;
            return _slotAmmoTypeIds[_slot];
        }
}
}
